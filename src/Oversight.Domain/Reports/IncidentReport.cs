namespace Oversight.Domain.Reports;

/// <summary>An incoming email about an incident or damage, exactly as the agent receives it.</summary>
public sealed record IncidentReport(
    string Id,
    string SenderAddress,
    string SenderName,
    string Subject,
    string Body,
    IReadOnlyList<ReportAttachment> Attachments,
    DateOnly ReceivedOn)
{
    public bool HasAttachments => Attachments.Count > 0;

    /// <summary>The body and all attachment texts joined, for searches that need everything.</summary>
    public string AllText() =>
        Attachments.Count == 0
            ? Body
            : string.Join("\n\n", [Body, .. Attachments.Select(a => a.Content)]);
}
