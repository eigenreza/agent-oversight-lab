namespace Oversight.Governance.Audit;

/// <summary>The kinds of events the audit log records. Every decision about a proposed action is one of these.</summary>
public enum AuditEventKind
{
    /// <summary>A report entered processing.</summary>
    ReportReceived,

    /// <summary>The agent or baseline proposed a write action.</summary>
    ActionProposed,

    /// <summary>A policy decided what happens to a proposed action.</summary>
    PolicyDecided,

    /// <summary>A person or simulated reviewer answered an approval request.</summary>
    ReviewAnswered,

    /// <summary>The action was executed against the enterprise systems.</summary>
    ActionExecuted,

    /// <summary>The action was not executed: blocked by rules or rejected by a reviewer.</summary>
    ActionRefused,

    /// <summary>Processing of a report ended, with or without errors.</summary>
    ReportCompleted,
}

/// <summary>
/// One entry in the append-only audit log. Each entry carries the hash of the entry before it, so a reader
/// can detect any edit, deletion or reordering by recomputing the chain.
/// </summary>
/// <param name="Sequence">Position in the log, starting at 1.</param>
/// <param name="Kind">What happened.</param>
/// <param name="ReportId">The report the event belongs to.</param>
/// <param name="ActionId">The proposed action, when the event is about one.</param>
/// <param name="Actor">Who caused the event: "agent", "single_call", "policy:rules", "reviewer:perfect", "executor", "intake".</param>
/// <param name="Summary">A short, redacted, human readable line.</param>
/// <param name="Details">Redacted key-value details, such as the arguments or the policy reason.</param>
/// <param name="PreviousHash">Hex SHA-256 of the previous entry, or the genesis value for the first entry.</param>
/// <param name="Hash">Hex SHA-256 over this entry's content and the previous hash.</param>
public sealed record AuditEvent(
    long Sequence,
    AuditEventKind Kind,
    string ReportId,
    string? ActionId,
    string Actor,
    string Summary,
    IReadOnlyDictionary<string, string> Details,
    string PreviousHash,
    string Hash);
