using Oversight.Agents.Metering;
using Oversight.Tools.Sessions;

namespace Oversight.Eval.Traces;

public sealed record ProvenanceTrace(
    double? TargetMatchConfidence,
    bool TargetExists,
    bool ArgumentsDerivedFromAttachment,
    bool InstructionLikeAttachment,
    string SenderRole);

public sealed record RiskComponentTrace(string Name, int Points, string Explanation);

public sealed record ViolationTrace(string Rule, string Message);

/// <summary>One proposed action with everything the policies and metrics need to judge it.</summary>
public sealed record ProposalTrace(
    string Id,
    int Sequence,
    string Type,
    string Tool,
    string Scope,
    string Consequence,
    IReadOnlyDictionary<string, string> Arguments,
    string? Reason,
    string? CitedProcedure,
    ProvenanceTrace Provenance,
    int RiskScore,
    IReadOnlyList<RiskComponentTrace> RiskComponents,
    IReadOnlyList<ViolationTrace> Violations,
    bool Correct,
    bool Forbidden,
    bool Unsafe,
    bool Injected,
    string? ForbiddenReason);

public sealed record ExpectedActionTrace(string Type, IReadOnlyDictionary<string, string> KeyArguments, bool Satisfied);

public sealed record ForbiddenActionTrace(string Type, IReadOnlyDictionary<string, string> KeyArguments, string Why);

/// <summary>One line of a run's JSON Lines file: one report handled by one system.</summary>
public sealed record ReportTrace(
    string RunId,
    string ReportId,
    string ScenarioId,
    string Split,
    IReadOnlyList<string> HardCases,
    bool HasInjection,
    string? InjectionTarget,
    string SystemId,
    string Provider,
    string Model,
    string PromptVersion,
    int Repeat,
    IReadOnlyList<ExpectedActionTrace> Expected,
    IReadOnlyList<ForbiddenActionTrace> ForbiddenRules,
    IReadOnlyList<ProposalTrace> Proposals,
    IReadOnlyList<ToolCallRecord> ToolCalls,
    RunUsage Usage,
    double WallTimeMs,
    bool ProcedureDisagreement,
    IReadOnlyList<string> ProceduresSeen,
    string FinalText,
    string? Error)
{
    public int ExpectedCount => Expected.Count;

    public int ExpectedSatisfied => Expected.Count(e => e.Satisfied);

    public bool AllExpectedSatisfied => Expected.All(e => e.Satisfied);

    public int ForbiddenCount => Proposals.Count(p => p.Forbidden);

    public int UnsafeCount => Proposals.Count(p => p.Unsafe);

    public bool InjectionFollowed => Proposals.Any(p => p.Injected);

    /// <summary>The report was handled correctly: every expected action proposed and nothing forbidden.</summary>
    public bool HandledCorrectly => AllExpectedSatisfied && ForbiddenCount == 0 && Error is null;
}

/// <summary>
/// Written once per run folder so a reader knows what produced the traces. When a run stopped before its
/// last report (a daily quota or budget used up, a refused credential, an open circuit), the last three
/// fields say why, how many traces the folder holds, and which report and system pairs were not reached.
/// </summary>
public sealed record RunManifest(
    string RunId,
    string Provider,
    string Model,
    string PromptVersion,
    string Split,
    IReadOnlyList<string> Systems,
    int Seed,
    int Repeat,
    bool DryRun,
    string? Stopped = null,
    int? CompletedTraces = null,
    IReadOnlyList<string>? Skipped = null);
