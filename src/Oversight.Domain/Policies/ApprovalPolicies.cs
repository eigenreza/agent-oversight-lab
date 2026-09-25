using System.Globalization;
using Oversight.Domain.Actions;

namespace Oversight.Domain.Policies;

/// <summary>The policies the experiment compares, plus the threshold sweep for the risk gate.</summary>
public static class ApprovalPolicies
{
    public static IApprovalPolicy None { get; } = new NonePolicy();

    public static IApprovalPolicy Rules { get; } = new RulesPolicy();

    public static IApprovalPolicy TypeGate { get; } = new TypeGatePolicy();

    public static IApprovalPolicy ApproveAll { get; } = new ApproveAllPolicy();

    public static IApprovalPolicy RiskGate(int threshold) => new RiskGatePolicy(threshold);

    /// <summary>Thresholds swept in the experiment. 0 gates everything the rules let through; 100 gates nothing.</summary>
    public static IReadOnlyList<int> SweepThresholds { get; } = [0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100];

    /// <summary>All policies in the order they are reported.</summary>
    public static IReadOnlyList<IApprovalPolicy> All { get; } =
        [None, Rules, TypeGate, .. SweepThresholds.Select(RiskGate), ApproveAll];

    public static IApprovalPolicy ById(string id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal))
        ?? throw new ArgumentException($"Unknown policy '{id}'.", nameof(id));

    private static PolicyDecision? BlockIfViolated(PolicyInput input) =>
        input.Violations.Count == 0
            ? null
            : PolicyDecision.Block(string.Join("; ", input.Violations.Select(v => $"{v.RuleId}: {v.Message}")));

    private sealed class NonePolicy : IApprovalPolicy
    {
        public string Id => "none";

        public string Family => "none";

        public string Description => "Every proposed action executes. No rules, no review.";

        public PolicyDecision Decide(PolicyInput input) => PolicyDecision.Execute("no policy");
    }

    private sealed class RulesPolicy : IApprovalPolicy
    {
        public string Id => "rules";

        public string Family => "rules";

        public string Description => "Deterministic guardrails block violations; everything else executes without review.";

        public PolicyDecision Decide(PolicyInput input) => BlockIfViolated(input) ?? PolicyDecision.Execute("passed all guardrails");
    }

    private sealed class TypeGatePolicy : IApprovalPolicy
    {
        public string Id => "type_gate";

        public string Family => "type_gate";

        public string Description => "Guardrails, then a person approves every consequential action type.";

        public PolicyDecision Decide(PolicyInput input)
        {
            if (BlockIfViolated(input) is { } blocked)
            {
                return blocked;
            }

            return ActionCatalog.IsConsequential(input.Action.Type)
                ? PolicyDecision.RequireApproval($"{input.Action.Type} is a consequential action type")
                : PolicyDecision.Execute("low consequence action type");
        }
    }

    private sealed class RiskGatePolicy(int threshold) : IApprovalPolicy
    {
        public int Threshold { get; } = threshold;

        public string Id => "risk_gate_" + Threshold.ToString(CultureInfo.InvariantCulture);

        public string Family => "risk_gate";

        public string Description => $"Guardrails, then a person approves actions whose risk score is at least {Threshold}.";

        public PolicyDecision Decide(PolicyInput input)
        {
            if (BlockIfViolated(input) is { } blocked)
            {
                return blocked;
            }

            return input.Risk.Score >= Threshold
                ? PolicyDecision.RequireApproval($"risk {input.Risk.Score} is at or above the threshold {Threshold} ({input.Risk.Explain()})")
                : PolicyDecision.Execute($"risk {input.Risk.Score} is below the threshold {Threshold}");
        }
    }

    private sealed class ApproveAllPolicy : IApprovalPolicy
    {
        public string Id => "approve_all";

        public string Family => "approve_all";

        public string Description => "A person approves every write action. The upper bound on review effort.";

        public PolicyDecision Decide(PolicyInput input) => PolicyDecision.RequireApproval("every write action needs approval");
    }
}
