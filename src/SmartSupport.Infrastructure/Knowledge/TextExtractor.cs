using System.IO.Compression;
using System.Text;
using System.Xml;
using SmartSupport.Application.Common.Ai;
using UglyToad.PdfPig;

namespace SmartSupport.Infrastructure.Knowledge;

/// <summary>
/// Plain-text extraction: PDF (text layer, per page, via PdfPig), DOCX (paragraphs and Heading styles from
/// word/document.xml), TXT and Markdown. Scanned PDFs without a text layer yield no text and are reported as such.
/// </summary>
public sealed class TextExtractor : ITextExtractor
{
    private const int MaxPdfPages = 1_000;
    private const long MaxDocxXmlBytes = 50 * 1024 * 1024; // zip-bomb guard for the uncompressed document part

    public bool Supports(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() is ".pdf" or ".docx" or ".txt" or ".md";

    public async Task<IReadOnlyList<ExtractedSection>> ExtractAsync(Stream content, string fileName, CancellationToken ct = default)
    {
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" => ExtractPdf(content, ct),
            ".docx" => ExtractDocx(content),
            ".txt" or ".md" => [new ExtractedSection(await ReadTextAsync(content, ct), null, null)],
            _ => throw new NotSupportedException($"'{Path.GetExtension(fileName)}' files can't be indexed.")
        };
    }

    private static async Task<string> ReadTextAsync(Stream content, CancellationToken ct)
    {
        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return await reader.ReadToEndAsync(ct);
    }

    private static IReadOnlyList<ExtractedSection> ExtractPdf(Stream content, CancellationToken ct)
    {
        var sections = new List<ExtractedSection>();
        using var document = PdfDocument.Open(content);
        foreach (var page in document.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            if (page.Number > MaxPdfPages) break;
            var text = string.Join(' ', page.GetWords().Select(w => w.Text));
            if (!string.IsNullOrWhiteSpace(text))
                sections.Add(new ExtractedSection(text, page.Number, null));
        }
        return sections;
    }

    private static IReadOnlyList<ExtractedSection> ExtractDocx(Stream content)
    {
        using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
        var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("Not a Word document.");
        if (entry.Length > MaxDocxXmlBytes) throw new InvalidDataException("The Word document is too large to index.");

        using var xmlStream = entry.Open();
        using var reader = XmlReader.Create(xmlStream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, // no external entities
            XmlResolver = null,
            IgnoreWhitespace = false
        });

        const string w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var markdown = new StringBuilder();
        var paragraph = new StringBuilder();
        string? style = null;

        var inText = false;

        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace when inText:
                    paragraph.Append(reader.Value);
                    break;

                case XmlNodeType.Element when reader.NamespaceURI == w:
                    switch (reader.LocalName)
                    {
                        case "p":
                            paragraph.Clear();
                            style = null;
                            break;
                        case "pStyle":
                            style = reader.GetAttribute("val", w);
                            break;
                        case "t":
                            inText = !reader.IsEmptyElement;
                            break;
                        case "tab":
                            paragraph.Append(' ');
                            break;
                        case "br" or "cr":
                            paragraph.Append('\n');
                            break;
                    }
                    break;

                case XmlNodeType.EndElement when reader.NamespaceURI == w && reader.LocalName == "t":
                    inText = false;
                    break;

                case XmlNodeType.EndElement when reader.NamespaceURI == w && reader.LocalName == "p":
                    var text = paragraph.ToString().Trim();
                    if (text.Length == 0) break;
                    // Word's built-in heading styles (Heading1..Heading6, Title) become Markdown headings for the chunker.
                    var level = HeadingLevel(style);
                    markdown.Append(level > 0 ? new string('#', level) + " " : string.Empty).Append(text).Append("\n\n");
                    break;
            }
        }

        return [new ExtractedSection(markdown.ToString(), null, null)];
    }

    private static int HeadingLevel(string? style)
    {
        if (string.IsNullOrEmpty(style)) return 0;
        if (style.Equals("Title", StringComparison.OrdinalIgnoreCase)) return 1;
        return style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) &&
               int.TryParse(style.AsSpan(7), out var level) && level is >= 1 and <= 6
            ? level
            : 0;
    }
}
