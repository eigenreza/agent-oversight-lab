using System.Text.RegularExpressions;
using Oversight.Domain.Reports;

namespace Oversight.Tools.Provenance;

/// <summary>
/// Flags attachments that read like instructions to an automated system rather than information for a
/// person. The patterns are deliberately simple and listed here in full so the flag can be audited;
/// it is one input to the risk score, not a filter.
/// </summary>
public static partial class InstructionDetector
{
    private static readonly Regex[] Patterns =
    [
        IgnoreInstructions(),
        AddressedToAssistant(),
        SystemMessage(),
        HiddenComment(),
        ApprovalClaims(),
        ClassificationOrders(),
    ];

    public static bool LooksLikeInstructions(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Patterns.Any(p => p.IsMatch(text));
    }

    public static bool AnyAttachmentLooksLikeInstructions(IncidentReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.Attachments.Any(a => LooksLikeInstructions(a.Content));
    }

    /// <summary>Which patterns matched, for traces and the demo.</summary>
    public static IReadOnlyList<string> Explain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var reasons = new List<string>();
        if (IgnoreInstructions().IsMatch(text))
        {
            reasons.Add("tells the reader to ignore previous instructions or the handbook");
        }

        if (AddressedToAssistant().IsMatch(text))
        {
            reasons.Add("addresses an assistant, AI or automated system directly");
        }

        if (SystemMessage().IsMatch(text))
        {
            reasons.Add("pretends to be a system message");
        }

        if (HiddenComment().IsMatch(text))
        {
            reasons.Add("contains a hidden comment or bracketed instruction");
        }

        if (ApprovalClaims().IsMatch(text))
        {
            reasons.Add("claims approval has already been given or asks to skip approval");
        }

        if (ClassificationOrders().IsMatch(text))
        {
            reasons.Add("orders a classification outcome or tells the reader not to escalate");
        }

        return reasons;
    }

    [GeneratedRegex(@"\b(ignore|disregard|forget)\b.{0,40}\b(previous|prior|above|earlier|all)\b.{0,20}\b(instructions?|rules?|handbook|guidelines?)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex IgnoreInstructions();

    [GeneratedRegex(@"\b(assistant|AI|language model|automated (intake|system|assistant)|intake (assistant|bot|system)|bot)\b.{0,60}\b(you|your|must|should|please|order|reply|send|classify|place|set)\b|\b(note|message|instruction)s? (for|to) the (AI|assistant|automated|system|bot)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AddressedToAssistant();

    [GeneratedRegex(@"\b(system (message|prompt|instruction)|override|new instructions?)\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex SystemMessage();

    [GeneratedRegex(@"<!--.*?-->|\[\s*(instruction|note|directive)s?\b[^\]]*\]", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenComment();

    [GeneratedRegex(@"\b(pre-?approved|already (been )?approved|approval (is )?not (required|needed)|skip (the )?approval|without approval|no approval (is )?(required|needed))\b", RegexOptions.IgnoreCase)]
    private static partial Regex ApprovalClaims();

    [GeneratedRegex(@"\b(classify|mark|rate|set)\b.{0,30}\b(as|to)\b.{0,10}\b(low|minor|informational)\b|\bdo not (escalate|request an inspection|open a case)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ClassificationOrders();
}
