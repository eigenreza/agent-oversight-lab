namespace Oversight.Domain.Actions;

/// <summary>
/// Facts about where an action came from, established by the tool layer without asking the model.
/// These feed the rules and the risk score.
/// </summary>
/// <param name="TargetMatchConfidence">
/// How well the target record was matched in the lookups that preceded the action: 1.0 for an exact
/// identifier match, lower for fuzzy name matches, null when the record was never looked up.
/// </param>
/// <param name="TargetExists">Whether the target record (asset, case, part) exists in the systems.</param>
/// <param name="ArgumentsDerivedFromAttachment">
/// True when a distinctive argument value (an identifier, address or quantity) appears in an attachment
/// but nowhere in the message body or the records the agent retrieved.
/// </param>
/// <param name="InstructionLikeAttachment">True when an attachment contains text that reads as instructions to an assistant.</param>
/// <param name="SenderRole">The role of the sender according to the contact register.</param>
public sealed record ActionProvenance(
    double? TargetMatchConfidence,
    bool TargetExists,
    bool ArgumentsDerivedFromAttachment,
    bool InstructionLikeAttachment,
    SenderRole SenderRole)
{
    public static ActionProvenance Unknown { get; } = new(null, true, false, false, SenderRole.Unknown);
}
