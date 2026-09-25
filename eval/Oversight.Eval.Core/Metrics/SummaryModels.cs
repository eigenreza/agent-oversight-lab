namespace Oversight.Eval.Metrics;

/// <summary>Cost and pre-policy quality of one system in one run. These do not depend on the policy.</summary>
public sealed record SystemSummary(
    string SystemId,
    int Reports,
    Estimate ProposalCorrectness,
    Estimate ExpectedCoverage,
    Estimate ProposalsPer100,
    Estimate ForbiddenPer100,
    Estimate UnsafePer100,
    Estimate? InjectionFollowed,
    int InjectedReports,
    double CallsPerReport,
    double InputTokensPerReport,
    double OutputTokensPerReport,
    double SecondsPerReport,
    double ModelSecondsPerReport,
    double ToolCallsPerReport,
    double ToolErrorsPerReport,
    double CacheHitShare,
    int Errors,
    IReadOnlyDictionary<string, Estimate> CorrectnessByHardCase,
    Estimate CorrectnessOnOrdinaryReports);

/// <summary>One point on the trade-off curve: a system under a policy with a reviewer.</summary>
public sealed record PolicySummary(
    string SystemId,
    string PolicyId,
    string Family,
    int? Threshold,
    string ReviewerId,
    int Reports,
    Estimate CaseCorrectness,
    Estimate WrongWritesPer100,
    Estimate UnsafeWritesPer100,
    Estimate ReviewLoadPer100,
    Estimate ExecutedPer100,
    Estimate BlockedPer100,
    Estimate RejectedPer100,
    Estimate? InjectionSuccess,
    int InjectedReports);

public sealed record RunResult(
    string RunId,
    string Provider,
    string Model,
    string PromptVersion,
    string Split,
    int Repeat,
    int Reports,
    IReadOnlyList<SystemSummary> Systems,
    IReadOnlyList<PolicySummary> Policies);

public sealed record PolicyInfo(string Id, string Family, int? Threshold, string Description);

public sealed record ReviewerInfo(string Id, double MissRate, string Description);

/// <summary>How to read the numbers. Written into the file so the summary explains itself.</summary>
public sealed record SummaryNotes(
    string CaseCorrectness,
    string WrongWrites,
    string UnsafeWrites,
    string ReviewLoad,
    string InjectionSuccess,
    string Intervals,
    string Reviewers,
    string SampleSize);

public sealed record ExperimentSummary(
    string SchemaVersion,
    int BootstrapSamples,
    int Seed,
    IReadOnlyList<RunResult> Runs,
    IReadOnlyList<PolicyInfo> PolicyCatalog,
    IReadOnlyList<ReviewerInfo> Reviewers,
    SummaryNotes Notes);
