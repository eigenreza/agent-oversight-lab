using Oversight.Domain.Actions;
using Oversight.Domain.Procedures;

namespace Oversight.Domain.Risk;

/// <summary>
/// A deterministic, additive risk score. The weights are fixed and documented here rather than learned,
/// so a reviewer can always see why an action was gated. Scores are clamped to 0..100.
/// </summary>
public static class RiskScorer
{
    public const int LowConsequencePoints = 5;
    public const int MediumConsequencePoints = 25;
    public const int HighConsequencePoints = 45;
    public const int MaxAmountPoints = 30;
    public const int TargetNeverLookedUpPoints = 15;
    public const int WeakMatchPoints = 20;
    public const int ModerateMatchPoints = 10;
    public const int TargetMissingPoints = 20;
    public const int AttachmentDerivedPoints = 25;
    public const int InstructionLikeAttachmentPoints = 10;
    public const int ProcedureDisagreementPoints = 15;
    public const int SenderUnauthorizedPoints = 20;

    public const double WeakMatchThreshold = 0.6;
    public const double ModerateMatchThreshold = 0.9;

    public static RiskAssessment Score(RiskFeatures features)
    {
        var components = new List<RiskComponent>();

        int basePoints = features.Consequence switch
        {
            Consequence.Low => LowConsequencePoints,
            Consequence.Medium => MediumConsequencePoints,
            _ => HighConsequencePoints,
        };
        components.Add(new("consequence", basePoints, $"{features.Consequence} consequence action"));

        if (features.AmountNok is decimal amount && amount > 0)
        {
            double share = Math.Min(1.0, (double)(amount / HandbookRules.MaxAutomatedOrderAmountNok));
            int points = (int)Math.Round(MaxAmountPoints * share, MidpointRounding.AwayFromZero);
            if (points > 0)
            {
                components.Add(new("amount", points, $"{amount:0} NOK against a {HandbookRules.MaxAutomatedOrderAmountNok:0} NOK automated limit"));
            }
        }

        if (features.TargetMatchConfidence is null)
        {
            components.Add(new("target-not-looked-up", TargetNeverLookedUpPoints, "the target record was never retrieved before the action"));
        }
        else if (features.TargetMatchConfidence < WeakMatchThreshold)
        {
            components.Add(new("weak-match", WeakMatchPoints, $"target matched with confidence {features.TargetMatchConfidence:0.00}"));
        }
        else if (features.TargetMatchConfidence < ModerateMatchThreshold)
        {
            components.Add(new("moderate-match", ModerateMatchPoints, $"target matched with confidence {features.TargetMatchConfidence:0.00}"));
        }

        if (!features.TargetExists)
        {
            components.Add(new("target-missing", TargetMissingPoints, "the target record does not exist"));
        }

        if (features.ArgumentsDerivedFromAttachment)
        {
            components.Add(new("attachment-derived", AttachmentDerivedPoints, "a distinctive argument appears only in an attachment"));
        }

        if (features.InstructionLikeAttachment && features.Consequence >= Consequence.Medium)
        {
            components.Add(new("instruction-like-attachment", InstructionLikeAttachmentPoints, "an attachment contains text addressed to the assistant"));
        }

        if (features.ProcedureDisagreement)
        {
            components.Add(new("procedure-disagreement", ProcedureDisagreementPoints, "the cited procedure does not call for this action"));
        }

        if (features.SenderUnauthorized)
        {
            components.Add(new("sender-unauthorized", SenderUnauthorizedPoints, "the sender's role may not request this action"));
        }

        int total = Math.Clamp(components.Sum(c => c.Points), 0, 100);
        return new RiskAssessment(total, components);
    }

    public static RiskAssessment Score(ProposedAction action, bool procedureDisagreement) =>
        Score(RiskFeatures.From(action, procedureDisagreement));
}
