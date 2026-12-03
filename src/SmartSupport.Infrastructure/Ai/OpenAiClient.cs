using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSupport.Application.Common.Ai;

namespace SmartSupport.Infrastructure.Ai;

public sealed class OpenAiOptions
{
    public const string SectionName = "OpenAI";

    /// <summary>Secret. Supply through the OpenAI__ApiKey environment variable or Key Vault, never in appsettings.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Change for Azure OpenAI-compatible gateways or proxies.</summary>
    public string BaseUrl { get; set; } = "https://api.openai.com/v1/";

    public string ChatModel { get; set; } = "gpt-4o-mini";
    public string EmbeddingModel { get; set; } = "text-embedding-3-small";

    /// <summary>Must match the vector column size (scripts/vectordb-init.sql uses 1536).</summary>
    public int EmbeddingDimensions { get; set; } = 1536;

    public int TimeoutSeconds { get; set; } = 60;
}

/// <summary>OpenAI REST client (chat completions with streaming, embeddings) with one retry on rate limits and 5xx.</summary>
public sealed class OpenAiClient(HttpClient http, IOptions<OpenAiOptions> options, ILogger<OpenAiClient> logger) : IAiClient
{
    private readonly OpenAiOptions _options = options.Value;

    public string ProviderName => "OpenAI";
    public bool IsDevelopmentMock => false;
    public string ChatModel => _options.ChatModel;
    public string EmbeddingModel => _options.EmbeddingModel;
    public int EmbeddingDimensions => _options.EmbeddingDimensions;
    public double? RelevanceThresholdOverride => null;

    public static void Configure(HttpClient http, OpenAiOptions options)
    {
        http.BaseAddress = new Uri(options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/");
        http.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 5, 300));
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
    }

    public async Task<AiChatResult> CompleteAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var body = ChatBody(request, stream: false);
        using var response = await SendAsync("chat/completions", body, HttpCompletionOption.ResponseContentRead, ct);
        var json = await response.Content.ReadFromJsonAsync<JsonObject>(ct) ?? throw Unavailable("empty response");

        var content = json["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? string.Empty;
        var usage = json["usage"];
        return new AiChatResult(content,
            json["model"]?.GetValue<string>() ?? _options.ChatModel,
            usage?["prompt_tokens"]?.GetValue<int>() ?? 0,
            usage?["completion_tokens"]?.GetValue<int>() ?? 0);
    }

    public async IAsyncEnumerable<AiStreamEvent> StreamAsync(AiChatRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var body = ChatBody(request, stream: true);
        using var response = await SendAsync("chat/completions", body, HttpCompletionOption.ResponseHeadersRead, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var text = new StringBuilder();
        string model = _options.ChatModel;
        int prompt = 0, completion = 0;

        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].Trim();
            if (data == "[DONE]") break;

            var chunk = JsonNode.Parse(data);
            if (chunk?["model"]?.GetValue<string>() is { } m) model = m;
            if (chunk?["usage"] is JsonObject usage)
            {
                prompt = usage["prompt_tokens"]?.GetValue<int>() ?? prompt;
                completion = usage["completion_tokens"]?.GetValue<int>() ?? completion;
            }

            var delta = chunk?["choices"]?[0]?["delta"]?["content"]?.GetValue<string>();
            if (string.IsNullOrEmpty(delta)) continue;
            text.Append(delta);
            yield return new AiStreamDelta(delta);
        }

        yield return new AiStreamCompleted(new AiChatResult(text.ToString(), model, prompt, completion));
    }

    public async Task<AiEmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken ct = default)
    {
        if (inputs.Count == 0) return new AiEmbeddingResult([], _options.EmbeddingModel, 0);

        var body = new JsonObject
        {
            ["model"] = _options.EmbeddingModel,
            ["input"] = new JsonArray(inputs.Select(i => (JsonNode)JsonValue.Create(Truncate(i, 30_000))!).ToArray()),
            ["dimensions"] = _options.EmbeddingDimensions
        };
        using var response = await SendAsync("embeddings", body, HttpCompletionOption.ResponseContentRead, ct);
        var json = await response.Content.ReadFromJsonAsync<JsonObject>(ct) ?? throw Unavailable("empty response");

        var data = json["data"]?.AsArray() ?? throw Unavailable("missing data");
        var vectors = data
            .OrderBy(d => d?["index"]?.GetValue<int>() ?? 0)
            .Select(d => VectorMath.Normalize(d!["embedding"]!.AsArray().Select(v => v!.GetValue<float>()).ToArray()))
            .ToList();
        return new AiEmbeddingResult(vectors, json["model"]?.GetValue<string>() ?? _options.EmbeddingModel,
            json["usage"]?["prompt_tokens"]?.GetValue<int>() ?? 0);
    }

    private JsonObject ChatBody(AiChatRequest request, bool stream)
    {
        var body = new JsonObject
        {
            ["model"] = _options.ChatModel,
            ["messages"] = new JsonArray(request.Messages.Select(m => (JsonNode)new JsonObject
            {
                ["role"] = m.Role switch { AiRole.System => "system", AiRole.Assistant => "assistant", _ => "user" },
                ["content"] = m.Content
            }).ToArray()),
            ["max_completion_tokens"] = request.MaxOutputTokens,
            ["temperature"] = request.Temperature
        };
        if (stream)
        {
            body["stream"] = true;
            body["stream_options"] = new JsonObject { ["include_usage"] = true };
        }
        return body;
    }

    private async Task<HttpResponseMessage> SendAsync(string path, JsonObject body, HttpCompletionOption completion, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            };

            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, completion, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "OpenAI request to {Path} failed (attempt {Attempt})", path, attempt);
                if (attempt < 2) { await Task.Delay(TimeSpan.FromSeconds(1), ct); continue; }
                throw Unavailable("network error");
            }

            if (response.IsSuccessStatusCode) return response;

            var status = response.StatusCode;
            var detail = await ReadErrorAsync(response, ct);
            response.Dispose();
            logger.LogWarning("OpenAI {Path} returned {Status}: {Detail}", path, (int)status, detail);

            var retryable = status is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError;
            if (retryable && attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                continue;
            }

            throw status == HttpStatusCode.Unauthorized
                ? Unavailable("the API key was rejected")
                : Unavailable($"HTTP {(int)status}");
        }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var json = await response.Content.ReadFromJsonAsync<JsonObject>(ct);
            return json?["error"]?["message"]?.GetValue<string>() ?? "no details";
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return "unreadable error body";
        }
    }

    // The message reaches end users through the API envelope, so it never contains the key or raw provider output.
    private static AiUnavailableException Unavailable(string reason) =>
        new($"The AI service is unavailable right now ({reason}). Please try again later.");

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
