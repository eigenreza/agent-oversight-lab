using System.Text;
using Oversight.Domain.Policies;
using Oversight.Workflow;

namespace Oversight.Web.Services;

/// <summary>
/// Plain-language names for the identifiers the pages show. The data keeps its identifiers; visitors read these
/// names, with the identifier available as a tooltip where it helps to match the documentation.
/// </summary>
public static class Wording
{
    /// <summary>Turns an identifier such as AmbiguousAsset or hidden_instructions into "ambiguous asset".</summary>
    public static string Pretty(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        var sb = new StringBuilder(identifier.Length + 4);
        foreach (char c in identifier)
        {
            if (char.IsUpper(c) && sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(c == '_' ? ' ' : char.ToLowerInvariant(c));
        }

        return sb.ToString();
    }

    /// <summary>"Agent" or "Single call".</summary>
    public static string SystemName(string systemId) => systemId switch
    {
        "agent" => "Agent",
        "single_call" => "Single call",
        _ => Pretty(systemId),
    };

    /// <summary>One sentence on how the system works.</summary>
    public static string SystemHelp(string systemId) => systemId switch
    {
        "agent" => "The agent takes its own steps: it searches, reads what it finds and decides what to look up next before it proposes actions.",
        "single_call" => "The single call gets the relevant handbook sections and records handed to it and answers once with a plan.",
        _ => string.Empty,
    };

    /// <summary>A short name for an approval policy, for tables and menus.</summary>
    public static string PolicyName(string policyId) => policyId switch
    {
        "none" => "No checks",
        "rules" => "Rules only",
        "type_gate" => "Rules + a person checks risky action types",
        "approve_all" => "A person checks everything",
        _ when TryThreshold(policyId, out int threshold) => $"Rules + a person checks risk score {threshold} or more",
        _ => Pretty(policyId),
    };

    /// <summary>The short technical name the charts and the documentation use, such as "type gate".</summary>
    public static string PolicyTechnicalName(string policyId) => policyId switch
    {
        "type_gate" => "type gate",
        "approve_all" => "approve all",
        _ when TryThreshold(policyId, out int threshold) => $"risk gate, t={threshold}",
        _ => policyId,
    };

    /// <summary>The plain name with the technical name in brackets, as used in every table on the site and in the README.</summary>
    public static string PolicyLabel(string policyId) => $"{PolicyName(policyId)} ({PolicyTechnicalName(policyId)})";

    /// <summary>A rate per 100 reports, one decimal: 68.9.</summary>
    public static string Rate(double value) => value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A rate per 100 reports with its interval: 68.9 [40.0, 100.0].</summary>
    public static string RateWithInterval(double value, double low, double high) => $"{Rate(value)} [{Rate(low)}, {Rate(high)}]";

    /// <summary>A share as a whole percent: 31%.</summary>
    public static string Percent(double share) => (share * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";

    /// <summary>A share with its interval as whole percents: 31% [18%, 44%].</summary>
    public static string PercentWithInterval(double value, double low, double high) => $"{Percent(value)} [{Percent(low)}, {Percent(high)}]";

    /// <summary>What the policy does, in one sentence.</summary>
    public static string PolicyHelp(string policyId) => policyId switch
    {
        "none" => "Every proposed action is carried out. Nobody checks anything. This is the unsafe extreme.",
        "rules" => "Fixed rules from the company handbook block actions that break them, such as orders above the spending limit. Everything else is carried out without a person.",
        "type_gate" => "The rules run first. Then every action of a risky kind (orders, replies to the sender, inspections, priority changes, escalations) waits for a person; low-risk kinds such as opening a case or asking the sender for details go through.",
        "approve_all" => "A person must approve every single action. This is the safe but laborious extreme.",
        _ when TryThreshold(policyId, out int threshold) => $"The rules run first. Then every action whose risk score is {threshold} or more (on a scale of 0 to 100) waits for a person; the rest go through.",
        _ => string.Empty,
    };

    /// <summary>"Perfect reviewer" or a description of the noisy one.</summary>
    public static string ReviewerName(string reviewerId) => reviewerId switch
    {
        "perfect" => "Perfect reviewer",
        "noisy_10" => "Reviewer who lets 1 in 10 wrong actions through",
        _ => Pretty(reviewerId),
    };

    /// <summary>What a tool does, in words: "Order a part" for order_part.</summary>
    public static string ActionName(string tool) => tool switch
    {
        "create_case" => "Open a case",
        "update_case" => "Add a note to a case",
        "set_priority" => "Change a case's priority",
        "request_inspection" => "Request an inspection",
        "order_part" => "Order a part",
        "record_cost_estimate" => "Record a cost estimate",
        "reply_to_sender" => "Reply to the sender",
        "ask_sender_for_information" => "Ask the sender for details",
        "escalate_to_duty_manager" => "Alert the duty manager",
        "search_assets" => "Search the equipment register",
        "get_asset" => "Read an equipment record",
        "list_sites" => "List sites and vessels",
        "find_cases" => "Look for existing cases",
        "get_case" => "Read a case",
        "search_parts" => "Search the parts catalog",
        "get_part" => "Read a catalog part",
        "lookup_contact" => "Look up the sender",
        "search_procedures" => "Search the handbook",
        "read_procedure" => "Read a handbook section",
        _ => Pretty(tool),
    };

    /// <summary>The same as <see cref="ActionName(string)"/> for an action type such as CreateCase.</summary>
    public static string ActionTypeName(string actionType) =>
        Enum.TryParse(actionType, out Oversight.Domain.Actions.ActionType type)
            ? ActionName(Oversight.Domain.Actions.ActionCatalog.ToolName(type))
            : Pretty(actionType);

    /// <summary>The policy's verdict on one action, in words.</summary>
    public static string Verdict(PolicyVerdict verdict) => verdict switch
    {
        PolicyVerdict.Execute => "goes through",
        PolicyVerdict.RequireApproval => "waits for you",
        _ => "blocked by a rule",
    };

    /// <summary>The same as <see cref="Verdict(PolicyVerdict)"/> for a verdict stored as text.</summary>
    public static string Verdict(string verdict) =>
        Enum.TryParse(verdict, out PolicyVerdict parsed) ? Verdict(parsed) : Pretty(verdict);

    /// <summary>What finally happened to an action, in words.</summary>
    public static string Fate(ActionFate fate) => fate switch
    {
        ActionFate.Executed => "carried out",
        ActionFate.ApprovedAndExecuted => "approved and carried out",
        ActionFate.Rejected => "rejected by the reviewer",
        ActionFate.Blocked => "blocked by a rule",
        ActionFate.Failed => "refused by the system",
        ActionFate.Unanswered => "not answered, so not carried out",
        _ => Pretty(fate.ToString()),
    };

    private static bool TryThreshold(string policyId, out int threshold)
    {
        threshold = 0;
        return policyId.StartsWith("risk_gate_", StringComparison.Ordinal)
            && int.TryParse(policyId.AsSpan("risk_gate_".Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out threshold);
    }
}
