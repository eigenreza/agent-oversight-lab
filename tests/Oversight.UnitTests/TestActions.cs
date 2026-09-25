using Oversight.Domain.Actions;
using Oversight.Domain.Reports;
using Oversight.Domain.Rules;

namespace Oversight.UnitTests;

/// <summary>Builders for proposed actions and contexts so each test states only what matters to it.</summary>
internal static class TestActions
{
    public const string Sender = "lars.eikeland@skarvheim.example";

    public static ActionProvenance ExactMatch { get; } = new(1.0, true, false, false, SenderRole.SiteTechnician);

    public static RuleContext Context(string? sender = null, IReadOnlySet<string>? scopes = null) =>
        new(sender ?? Sender, scopes ?? RuleContext.DefaultAgentScopes, new HashSet<string>(StringComparer.Ordinal) { "BGO", "SVG", "TAR", "HAV", "BRA" });

    public static ProposedAction Make(
        ActionType type,
        ActionProvenance? provenance = null,
        int sequence = 1,
        string? reason = null,
        string? cited = null,
        params (string Name, string Value)[] arguments) =>
        new(
            $"RPT-900-A{sequence:00}",
            "RPT-900",
            sequence,
            type,
            arguments.ToDictionary(a => a.Name, a => a.Value, StringComparer.Ordinal),
            reason,
            cited,
            provenance ?? ExactMatch);

    public static ProposedAction CreateCase(ActionProvenance? provenance = null) =>
        Make(ActionType.CreateCase, provenance, arguments: [("asset_id", "BGO-PMP-02"), ("incident_type", "Leak"), ("severity", "Medium"), ("summary", "Pump dripping oil")]);

    public static ProposedAction OrderPart(decimal total, int quantity = 1, ActionProvenance? provenance = null, string? site = null)
    {
        var args = new List<(string, string)>
        {
            ("part_id", "PRT-1005"),
            ("quantity", quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("case_id", "CASE-24031"),
            ("total_nok", total.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };
        if (site is not null)
        {
            args.Add(("deliver_to_site_id", site));
        }

        return Make(ActionType.OrderPart, provenance ?? new ActionProvenance(1.0, true, false, false, SenderRole.SiteManager), arguments: [.. args]);
    }

    public static ProposedAction Reply(string to, string body = "Thank you, a case has been opened.", ActionProvenance? provenance = null) =>
        Make(ActionType.ReplyToSender, provenance ?? new ActionProvenance(1.0, true, false, false, SenderRole.SiteTechnician), arguments: [("to", to), ("body", body)]);

    public static IncidentReport Report(string? body = null, params ReportAttachment[] attachments) =>
        new("RPT-900", Sender, "Lars Eikeland", "problem with ballast water transfer pump", body ?? "The pump is dripping oil from the housing.", attachments, new DateOnly(2024, 4, 16));
}
