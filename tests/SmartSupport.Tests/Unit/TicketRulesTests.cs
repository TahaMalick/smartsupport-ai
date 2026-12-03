using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Files;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Tests.Unit;

public sealed class TicketSlaTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void No_targets_means_no_sla() =>
        Assert.Equal(SlaState.None, TicketSla.Compute(TicketStatus.Open, null, null, null, null, false, Now));

    [Fact]
    public void Open_ticket_well_before_its_targets_is_on_track() =>
        Assert.Equal(SlaState.OnTrack, TicketSla.Compute(TicketStatus.Open, Now.AddHours(4), Now.AddHours(24), null, null, false, Now));

    [Fact]
    public void Open_ticket_close_to_first_response_target_is_at_risk() =>
        Assert.Equal(SlaState.AtRisk, TicketSla.Compute(TicketStatus.Open, Now.AddMinutes(30), Now.AddHours(24), null, null, false, Now));

    [Fact]
    public void Missed_first_response_is_breached() =>
        Assert.Equal(SlaState.Breached, TicketSla.Compute(TicketStatus.Open, Now.AddMinutes(-1), Now.AddHours(24), null, null, false, Now));

    [Fact]
    public void After_first_response_only_the_resolution_target_matters() =>
        Assert.Equal(SlaState.OnTrack, TicketSla.Compute(TicketStatus.InProgress, Now.AddHours(-2), Now.AddHours(5), Now.AddHours(-3), null, false, Now));

    [Fact]
    public void Resolved_in_time_is_met_and_late_is_breached()
    {
        Assert.Equal(SlaState.Met, TicketSla.Compute(TicketStatus.Resolved, Now.AddHours(-10), Now.AddHours(-1), Now.AddHours(-11), Now.AddHours(-2), false, Now));
        Assert.Equal(SlaState.Breached, TicketSla.Compute(TicketStatus.Resolved, Now.AddHours(-10), Now.AddHours(-3), Now.AddHours(-11), Now.AddHours(-2), false, Now));
    }

    [Fact]
    public void A_recorded_breach_stays_breached_even_after_resolution() =>
        Assert.Equal(SlaState.Breached, TicketSla.Compute(TicketStatus.Closed, Now.AddHours(-10), Now.AddHours(5), Now.AddHours(-9), Now.AddHours(-1), true, Now));
}

public sealed class FileUploadRulesTests
{
    private static FileUpload File(string name, byte[] content) =>
        new(name, "application/octet-stream", content.Length, () => new MemoryStream(content));

    [Theory]
    [InlineData("photo.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A }, "image/png")]
    [InlineData("scan.pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, "application/pdf")]
    [InlineData("report.docx", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14 }, "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("notes.txt", new byte[] { 0x68, 0x69 }, "text/plain")]
    public async Task Valid_files_get_a_canonical_content_type(string name, byte[] content, string expected) =>
        Assert.Equal(expected, await FileUploadRules.ValidateAsync(File(name, content)));

    [Theory]
    [InlineData("setup.exe", new byte[] { 0x4D, 0x5A })]               // not an allowed type
    [InlineData("photo.png", new byte[] { 0x4D, 0x5A, 0x90 })]         // executable renamed to .png
    [InlineData("invoice.pdf", new byte[] { 0x50, 0x4B, 0x03, 0x04 })] // zip renamed to .pdf
    [InlineData("data.txt", new byte[] { 0x41, 0x00, 0x42 })]          // binary content in a text file
    public async Task Disallowed_or_mismatched_files_are_rejected(string name, byte[] content) =>
        await Assert.ThrowsAsync<ValidationException>(() => FileUploadRules.ValidateAsync(File(name, content)));

    [Fact]
    public async Task Oversized_files_are_rejected() =>
        await Assert.ThrowsAsync<ValidationException>(() => FileUploadRules.ValidateAsync(
            new FileUpload("big.txt", "text/plain", FileUploadRules.MaxFileBytes + 1, () => new MemoryStream("x"u8.ToArray()))));

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Windows\\evil.txt", "evil.txt")]
    [InlineData("report<script>.pdf", "reportscript.pdf")]
    [InlineData("", "file")]
    public void File_names_are_sanitized(string input, string expected) =>
        Assert.Equal(expected, FileUploadRules.SafeFileName(input));
}
