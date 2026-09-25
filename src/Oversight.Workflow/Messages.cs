using Oversight.Agents.Metering;
using Oversight.Domain.Actions;
using Oversight.Domain.Reports;

namespace Oversight.Workflow;

/// <summary>The message that starts an intake run: one report, the system that should handle it and the policy to apply.</summary>
public sealed record IntakeRequest(IncidentReport Report, string SystemId, string PolicyId);

/// <summary>What the proposing stage produced. Nothing has been written to the systems at this point.</summary>
public sealed record ProposalBatch(
    IncidentReport Report,
    string SystemId,
    string PolicyId,
    IReadOnlyList<ProposedAction> Proposals,
    bool ProcedureDisagreement,
    RunUsage Usage,
    double WallTimeMs,
    string? Error);

/// <summary>One action a person is asked to approve, with the facts they need to decide.</summary>
public sealed record GatedAction(
    string ActionId,
    int Sequence,
    string Tool,
    IReadOnlyDictionary<string, string> Arguments,
    string? Reason,
    string? CitedProcedure,
    int RiskScore,
    string RiskExplanation,
    string PolicyReason);

/// <summary>The request sent out of the workflow through the approval port. Empty when nothing needs review.</summary>
public sealed record ApprovalRequest(string ReportId, string SystemId, string PolicyId, IReadOnlyList<GatedAction> Actions)
{
    public bool NeedsReview => Actions.Count > 0;
}

public sealed record ApprovalDecision(string ActionId, bool Approved, string? Comment = null);

/// <summary>The answer that comes back through the approval port.</summary>
public sealed record ApprovalResponse(string ReviewerId, IReadOnlyList<ApprovalDecision> Decisions)
{
    public static ApprovalResponse Empty(string reviewerId) => new(reviewerId, []);

    public bool? DecisionFor(string actionId) =>
        Decisions.FirstOrDefault(d => string.Equals(d.ActionId, actionId, StringComparison.Ordinal))?.Approved;
}

/// <summary>What finally happened to one proposed action.</summary>
public enum ActionFate
{
    /// <summary>The policy let it through and it was written.</summary>
    Executed,

    /// <summary>A reviewer approved it and it was written.</summary>
    ApprovedAndExecuted,

    /// <summary>A reviewer rejected it.</summary>
    Rejected,

    /// <summary>A guardrail blocked it; nobody was asked.</summary>
    Blocked,

    /// <summary>It was allowed but the systems refused it (for example a 404 or 422).</summary>
    Failed,

    /// <summary>A reviewer gave no answer for it; treated as rejected.</summary>
    Unanswered,
}

public sealed record ActionResult(
    string ActionId,
    int Sequence,
    string Tool,
    IReadOnlyDictionary<string, string> Arguments,
    int RiskScore,
    string PolicyVerdict,
    string PolicyReason,
    ActionFate Fate,
    string Message,
    string? CreatedId);

/// <summary>The output of one intake run.</summary>
public sealed record IntakeOutcome(
    string ReportId,
    string SystemId,
    string PolicyId,
    IReadOnlyList<ActionResult> Actions,
    string? ProposalError)
{
    public int ReviewedCount => Actions.Count(a => a.Fate is ActionFate.ApprovedAndExecuted or ActionFate.Rejected or ActionFate.Unanswered);

    public int ExecutedCount => Actions.Count(a => a.Fate is ActionFate.Executed or ActionFate.ApprovedAndExecuted);
}

/// <summary>The plan the govern stage stores in workflow state for the finalize stage. Survives a restart with the checkpoint.</summary>
public sealed record PlannedAction(
    ProposedAction Action,
    string Verdict,
    string Reason,
    int RiskScore,
    string RiskExplanation,
    IReadOnlyList<string> Violations);

public sealed record IntakePlan(IncidentReport Report, string SystemId, string PolicyId, IReadOnlyList<PlannedAction> Actions, string? ProposalError);
