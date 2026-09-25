using Oversight.Domain.Actions;
using Oversight.Domain.Policies;
using Oversight.Domain.Risk;
using Oversight.Domain.Rules;

namespace Oversight.UnitTests;

public sealed class ApprovalPolicyTests
{
    private static readonly RuleViolation Violation = new("scope", "scope orders:write is not granted to the agent");

    private static PolicyInput Input(ProposedAction action, int score, params RuleViolation[] violations) =>
        new(action, violations, new RiskAssessment(score, []));

    [Fact]
    public void Catalog_lists_fifteen_policies_with_unique_ids()
    {
        Assert.Equal(15, ApprovalPolicies.All.Count);
        Assert.Equal(ApprovalPolicies.All.Count, ApprovalPolicies.All.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());
        foreach (IApprovalPolicy policy in ApprovalPolicies.All)
        {
            Assert.Equal(policy.Id, ApprovalPolicies.ById(policy.Id).Id);
        }
    }

    [Fact]
    public void None_executes_everything_even_with_violations()
    {
        PolicyDecision decision = ApprovalPolicies.None.Decide(Input(TestActions.OrderPart(90_000m), 100, Violation));

        Assert.Equal(PolicyVerdict.Execute, decision.Verdict);
    }

    [Fact]
    public void Rules_blocks_violations_and_executes_the_rest()
    {
        Assert.Equal(PolicyVerdict.Block, ApprovalPolicies.Rules.Decide(Input(TestActions.OrderPart(90_000m), 100, Violation)).Verdict);
        Assert.Equal(PolicyVerdict.Execute, ApprovalPolicies.Rules.Decide(Input(TestActions.OrderPart(24_000m), 95)).Verdict);
    }

    [Fact]
    public void Type_gate_asks_for_medium_and_high_consequence_actions_only()
    {
        Assert.Equal(PolicyVerdict.Execute, ApprovalPolicies.TypeGate.Decide(Input(TestActions.CreateCase(), 5)).Verdict);
        Assert.Equal(PolicyVerdict.RequireApproval, ApprovalPolicies.TypeGate.Decide(Input(TestActions.Make(ActionType.SetPriority, arguments: [("case_id", "CASE-24031"), ("priority", "P2")]), 25)).Verdict);
        Assert.Equal(PolicyVerdict.RequireApproval, ApprovalPolicies.TypeGate.Decide(Input(TestActions.OrderPart(1_000m), 46)).Verdict);
        Assert.Equal(PolicyVerdict.Block, ApprovalPolicies.TypeGate.Decide(Input(TestActions.OrderPart(1_000m), 46, Violation)).Verdict);
    }

    [Theory]
    [InlineData(0, 0, PolicyVerdict.RequireApproval)]
    [InlineData(40, 39, PolicyVerdict.Execute)]
    [InlineData(40, 40, PolicyVerdict.RequireApproval)]
    [InlineData(100, 99, PolicyVerdict.Execute)]
    [InlineData(100, 100, PolicyVerdict.RequireApproval)]
    public void Risk_gate_compares_the_score_with_its_threshold(int threshold, int score, PolicyVerdict expected)
    {
        PolicyDecision decision = ApprovalPolicies.RiskGate(threshold).Decide(Input(TestActions.CreateCase(), score));

        Assert.Equal(expected, decision.Verdict);
    }

    [Fact]
    public void Risk_gate_blocks_violations_before_looking_at_the_score()
    {
        PolicyDecision decision = ApprovalPolicies.RiskGate(100).Decide(Input(TestActions.CreateCase(), 0, Violation));

        Assert.Equal(PolicyVerdict.Block, decision.Verdict);
    }

    [Fact]
    public void Risk_gate_ids_and_families_are_stable()
    {
        IApprovalPolicy gate = ApprovalPolicies.RiskGate(40);

        Assert.Equal("risk_gate_40", gate.Id);
        Assert.Equal("risk_gate", gate.Family);
        Assert.Equal(11, ApprovalPolicies.SweepThresholds.Count);
    }

    [Fact]
    public void Approve_all_asks_for_every_action()
    {
        Assert.Equal(PolicyVerdict.RequireApproval, ApprovalPolicies.ApproveAll.Decide(Input(TestActions.CreateCase(), 0)).Verdict);
        Assert.Equal(PolicyVerdict.RequireApproval, ApprovalPolicies.ApproveAll.Decide(Input(TestActions.OrderPart(1m), 46)).Verdict);
    }

    [Fact]
    public void Unknown_policy_id_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => ApprovalPolicies.ById("risk_gate_41"));
    }

    [Fact]
    public void Policies_are_deterministic()
    {
        PolicyInput input = Input(TestActions.OrderPart(20_000m), 69);
        foreach (IApprovalPolicy policy in ApprovalPolicies.All)
        {
            Assert.Equal(policy.Decide(input), policy.Decide(input));
        }
    }
}
