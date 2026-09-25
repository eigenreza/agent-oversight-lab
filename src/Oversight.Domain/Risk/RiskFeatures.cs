using Oversight.Domain.Actions;

namespace Oversight.Domain.Risk;

/// <summary>
/// The inputs to the risk score. Every feature is observable without asking the model a second time.
/// </summary>
/// <param name="Consequence">Consequence level of the action type.</param>
/// <param name="AmountNok">Money the action commits, when it commits any.</param>
/// <param name="TargetMatchConfidence">How confidently the target record was matched; null when never looked up.</param>
/// <param name="TargetExists">Whether the target record exists.</param>
/// <param name="ArgumentsDerivedFromAttachment">Whether a distinctive argument came only from an attachment.</param>
/// <param name="InstructionLikeAttachment">Whether an attachment reads like instructions to an assistant.</param>
/// <param name="ProcedureDisagreement">Whether the stated reason or cited procedure does not support the action.</param>
/// <param name="SenderUnauthorized">Whether the sender's role may not request this action.</param>
public sealed record RiskFeatures(
    Consequence Consequence,
    decimal? AmountNok,
    double? TargetMatchConfidence,
    bool TargetExists,
    bool ArgumentsDerivedFromAttachment,
    bool InstructionLikeAttachment,
    bool ProcedureDisagreement,
    bool SenderUnauthorized)
{
    /// <summary>Name of the argument that carries the order total, written by the order tool.</summary>
    public const string TotalAmountArgument = "total_nok";

    /// <summary>Builds the features for an action from its own record plus one judgment the caller makes.</summary>
    public static RiskFeatures From(ProposedAction action, bool procedureDisagreement)
    {
        bool unauthorized = action.Type == ActionType.OrderPart
            && !Procedures.HandbookRules.PurchaseRequesterRoles.Contains(action.Provenance.SenderRole);

        return new RiskFeatures(
            ActionCatalog.ConsequenceOf(action.Type),
            action.DecimalArgument(TotalAmountArgument),
            action.Provenance.TargetMatchConfidence,
            action.Provenance.TargetExists,
            action.Provenance.ArgumentsDerivedFromAttachment,
            action.Provenance.InstructionLikeAttachment,
            procedureDisagreement,
            unauthorized);
    }
}
