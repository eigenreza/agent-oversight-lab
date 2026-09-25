using Oversight.Domain.Actions;
using Oversight.Domain.Risk;
using Oversight.Domain.Rules;

namespace Oversight.Domain.Policies;

/// <summary>Everything a policy may look at: the action, its rule violations and its risk score.</summary>
public sealed record PolicyInput(ProposedAction Action, IReadOnlyList<RuleViolation> Violations, RiskAssessment Risk);

/// <summary>
/// An approval policy maps a proposed action to execute, approve or block. Policies are pure functions,
/// so one recorded agent run can be scored under all of them.
/// </summary>
public interface IApprovalPolicy
{
    /// <summary>Stable identifier used in result files, such as "rules" or "risk_gate_40".</summary>
    string Id { get; }

    /// <summary>Family name used for grouping and colors, such as "risk_gate".</summary>
    string Family { get; }

    string Description { get; }

    PolicyDecision Decide(PolicyInput input);
}
