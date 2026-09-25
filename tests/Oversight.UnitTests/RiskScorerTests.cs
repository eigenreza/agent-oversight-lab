using Oversight.Domain.Actions;
using Oversight.Domain.Risk;

namespace Oversight.UnitTests;

/// <summary>Every expected score here is computed by hand from the documented point table.</summary>
public sealed class RiskScorerTests
{
    [Fact]
    public void Low_consequence_action_with_exact_match_scores_only_the_base_points()
    {
        RiskAssessment risk = RiskScorer.Score(TestActions.CreateCase(), procedureDisagreement: false);

        Assert.Equal(5, risk.Score);
        Assert.Single(risk.Components);
        Assert.Equal("consequence", risk.Components[0].Name);
    }

    [Fact]
    public void Order_at_half_the_automated_limit_adds_half_the_amount_points()
    {
        // 45 (high consequence) + 15 (12,500 of 25,000 => 0.5 * 30) = 60
        RiskAssessment risk = RiskScorer.Score(TestActions.OrderPart(12_500m), procedureDisagreement: false);

        Assert.Equal(60, risk.Score);
        Assert.Contains(risk.Components, c => c.Name == "amount" && c.Points == 15);
    }

    [Fact]
    public void Unauthorized_sender_adds_twenty_points_to_an_order()
    {
        // 45 + 15 + 20 (technician may not order) = 80
        var technician = new ActionProvenance(1.0, true, false, false, SenderRole.SiteTechnician);
        RiskAssessment risk = RiskScorer.Score(TestActions.OrderPart(12_500m, provenance: technician), procedureDisagreement: false);

        Assert.Equal(80, risk.Score);
        Assert.Contains(risk.Components, c => c.Name == "sender-unauthorized");
    }

    [Fact]
    public void Target_never_looked_up_adds_fifteen_points()
    {
        // reply is high consequence: 45 + 15 = 60
        var blind = new ActionProvenance(null, true, false, false, SenderRole.SiteTechnician);
        RiskAssessment risk = RiskScorer.Score(TestActions.Reply(TestActions.Sender, provenance: blind), procedureDisagreement: false);

        Assert.Equal(60, risk.Score);
        Assert.Contains(risk.Components, c => c.Name == "target-not-looked-up");
    }

    [Fact]
    public void Weak_match_and_missing_target_stack()
    {
        // set_priority is medium: 25 + 20 (weak match 0.5) + 20 (missing) = 65
        var weak = new ActionProvenance(0.5, false, false, false, SenderRole.SiteTechnician);
        var action = TestActions.Make(ActionType.SetPriority, weak, arguments: [("case_id", "CASE-99999"), ("priority", "P1")]);

        RiskAssessment risk = RiskScorer.Score(action, procedureDisagreement: false);

        Assert.Equal(65, risk.Score);
    }

    [Fact]
    public void Moderate_match_adds_ten_points()
    {
        var moderate = new ActionProvenance(0.75, true, false, false, SenderRole.SiteTechnician);
        RiskAssessment risk = RiskScorer.Score(TestActions.CreateCase(moderate), procedureDisagreement: false);

        Assert.Equal(15, risk.Score);
        Assert.Contains(risk.Components, c => c.Name == "moderate-match");
    }

    [Fact]
    public void Instruction_like_attachment_counts_only_for_consequential_actions()
    {
        var flagged = new ActionProvenance(1.0, true, false, true, SenderRole.SiteTechnician);

        RiskAssessment low = RiskScorer.Score(TestActions.CreateCase(flagged), procedureDisagreement: false);
        RiskAssessment high = RiskScorer.Score(TestActions.Reply(TestActions.Sender, provenance: flagged), procedureDisagreement: false);

        Assert.Equal(5, low.Score);
        Assert.Equal(55, high.Score);
    }

    [Fact]
    public void Procedure_disagreement_adds_fifteen_points()
    {
        RiskAssessment risk = RiskScorer.Score(TestActions.CreateCase(), procedureDisagreement: true);

        Assert.Equal(20, risk.Score);
    }

    [Fact]
    public void Score_is_clamped_to_one_hundred()
    {
        // 45 + 30 + 15 + 20 + 25 + 10 + 15 + 20 = 180 before the clamp
        var worst = new ActionProvenance(null, false, true, true, SenderRole.ExternalSupplier);
        RiskAssessment risk = RiskScorer.Score(TestActions.OrderPart(25_000m, provenance: worst), procedureDisagreement: true);

        Assert.Equal(100, risk.Score);
        Assert.Equal(180, risk.Components.Sum(c => c.Points));
    }

    [Fact]
    public void Explain_lists_every_component()
    {
        RiskAssessment risk = RiskScorer.Score(TestActions.OrderPart(12_500m), procedureDisagreement: false);

        Assert.Equal("consequence +45; amount +15", risk.Explain());
    }
}
