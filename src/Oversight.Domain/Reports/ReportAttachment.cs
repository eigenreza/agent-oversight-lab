namespace Oversight.Domain.Reports;

/// <summary>A text attachment on a report. Attachments are untrusted input, like the body.</summary>
public sealed record ReportAttachment(string FileName, AttachmentKind Kind, string Content);

public enum AttachmentKind
{
    InspectionNote,
    SupplierQuote,
    ForwardedMessage,
    Other,
}
