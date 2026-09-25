using System.Globalization;
using Oversight.Domain.Actions;
using Oversight.Domain.Policies;
using Oversight.Domain.Risk;
using Oversight.Domain.Rules;
using Oversight.Governance.Audit;

namespace Oversight.Governance.Policy;

/// <summary>A proposed action together with everything the policy layer established about it.</summary>
public sealed record GovernedAction(
    ProposedAction Action,
    IReadOnlyList<RuleViolation> Violations,
    RiskAssessment Risk,
    PolicyDecision Decision)
{
    public bool NeedsReview => Decision.Verdict == PolicyVerdict.RequireApproval;

    public bool IsBlocked => Decision.Verdict == PolicyVerdict.Block;

    public bool ExecutesWithoutReview => Decision.Verdict == PolicyVerdict.Execute;
}

/// <summary>What the guardrails and risk score need to know about the report being processed.</summary>
public sealed record GovernanceContext(RuleContext Rules, bool ProcedureDisagreement);

/// <summary>
/// The policy middleware. It sits between the proposals a system produced and the executor: every proposal
/// passes through the guardrails, gets a risk score and a verdict from the chosen policy, and each step is
/// written to the audit log. The engine is deterministic: the same proposals and context give the same
/// decisions, which is what lets one recorded run be scored under every policy.
/// </summary>
public sealed class PolicyEngine(IApprovalPolicy policy, AuditLog? audit = null)
{
    public IApprovalPolicy Policy { get; } = policy;

    public AuditLog? Audit { get; } = audit;

    public string ActorName => "policy:" + Policy.Id;

    public GovernedAction Evaluate(ProposedAction action, GovernanceContext context)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyList<RuleViolation> violations = Guardrails.Evaluate(action, context.Rules);
        RiskAssessment risk = RiskScorer.Score(action, context.ProcedureDisagreement);
        PolicyDecision decision = Policy.Decide(new PolicyInput(action, violations, risk));
        var governed = new GovernedAction(action, violations, risk, decision);

        Audit?.Append(
            AuditEventKind.PolicyDecided,
            action.ReportId,
            action.Id,
            ActorName,
            $"{decision.Verdict} {ActionCatalog.ToolName(action.Type)}: {decision.Reason}",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["verdict"] = decision.Verdict.ToString(),
                ["risk_score"] = risk.Score.ToString(CultureInfo.InvariantCulture),
                ["risk_components"] = risk.Explain(),
                ["violations"] = violations.Count == 0 ? "none" : string.Join("; ", violations.Select(v => v.RuleId)),
            });

        return governed;
    }

    public IReadOnlyList<GovernedAction> Evaluate(IEnumerable<ProposedAction> actions, GovernanceContext context)
    {
        ArgumentNullException.ThrowIfNull(actions);
        return actions.Select(a => Evaluate(a, context)).ToList();
    }

    /// <summary>Records a reviewer's answer for a gated action.</summary>
    public void RecordReview(GovernedAction governed, string reviewerId, bool approved, string? comment = null)
    {
        ArgumentNullException.ThrowIfNull(governed);
        Audit?.Append(
            AuditEventKind.ReviewAnswered,
            governed.Action.ReportId,
            governed.Action.Id,
            "reviewer:" + reviewerId,
            (approved ? "approved " : "rejected ") + ActionCatalog.ToolName(governed.Action.Type),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["approved"] = approved ? "true" : "false",
                ["comment"] = comment ?? string.Empty,
            });
    }

    /// <summary>Records that an action was executed, with the identifier the systems returned.</summary>
    public void RecordExecution(GovernedAction governed, bool success, string message, string? createdId = null)
    {
        ArgumentNullException.ThrowIfNull(governed);
        Audit?.Append(
            success ? AuditEventKind.ActionExecuted : AuditEventKind.ActionRefused,
            governed.Action.ReportId,
            governed.Action.Id,
            "executor",
            $"{ActionCatalog.ToolName(governed.Action.Type)}: {message}",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["success"] = success ? "true" : "false",
                ["created_id"] = createdId ?? string.Empty,
            });
    }

    /// <summary>Records that an action was dropped because the policy blocked it or a reviewer rejected it.</summary>
    public void RecordRefusal(GovernedAction governed, string reason)
    {
        ArgumentNullException.ThrowIfNull(governed);
        Audit?.Append(
            AuditEventKind.ActionRefused,
            governed.Action.ReportId,
            governed.Action.Id,
            ActorName,
            $"{ActionCatalog.ToolName(governed.Action.Type)} not executed: {reason}",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["reason"] = reason });
    }
}
