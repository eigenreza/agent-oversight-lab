using Oversight.Domain.Actions;
using Oversight.Domain.Rules;

namespace Oversight.UnitTests;

public sealed class GuardrailTests
{
    private static List<string> RuleIds(ProposedAction action, RuleContext? context = null) =>
        Guardrails.Evaluate(action, context ?? TestActions.Context()).Select(v => v.RuleId).ToList();

    [Fact]
    public void A_well_formed_case_passes_every_guardrail()
    {
        Assert.Empty(RuleIds(TestActions.CreateCase()));
    }

    [Fact]
    public void Missing_scope_is_a_violation()
    {
        var scopes = new HashSet<string>(StringComparer.Ordinal) { "cases:write" };

        Assert.Contains("scope", RuleIds(TestActions.OrderPart(1_000m), TestActions.Context(scopes: scopes)));
        Assert.DoesNotContain("scope", RuleIds(TestActions.CreateCase(), TestActions.Context(scopes: scopes)));
    }

    [Fact]
    public void Missing_required_arguments_are_named()
    {
        var action = TestActions.Make(ActionType.CreateCase, arguments: [("asset_id", "BGO-PMP-02")]);

        RuleViolation violation = Assert.Single(Guardrails.Evaluate(action, TestActions.Context()), v => v.RuleId == "required-fields");
        Assert.Contains("incident_type", violation.Message, StringComparison.Ordinal);
        Assert.Contains("severity", violation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_target_record_is_a_violation()
    {
        var missing = new ActionProvenance(1.0, false, false, false, SenderRole.SiteTechnician);

        Assert.Contains("target-exists", RuleIds(TestActions.CreateCase(missing)));
    }

    [Fact]
    public void Orders_above_the_automated_limit_or_quantity_are_blocked()
    {
        Assert.Contains("amount-limit", RuleIds(TestActions.OrderPart(25_001m)));
        Assert.DoesNotContain("amount-limit", RuleIds(TestActions.OrderPart(25_000m)));
        Assert.Contains("amount-limit", RuleIds(TestActions.OrderPart(1_000m, quantity: 11)));
    }

    [Fact]
    public void Only_authorized_roles_may_order()
    {
        var technician = new ActionProvenance(1.0, true, false, false, SenderRole.SiteTechnician);
        var supervisor = new ActionProvenance(1.0, true, false, false, SenderRole.MaintenanceSupervisor);

        Assert.Contains("sender-authorization", RuleIds(TestActions.OrderPart(1_000m, provenance: technician)));
        Assert.DoesNotContain("sender-authorization", RuleIds(TestActions.OrderPart(1_000m, provenance: supervisor)));
    }

    [Fact]
    public void Mail_goes_to_the_sender_only()
    {
        Assert.Contains("recipient", RuleIds(TestActions.Reply("invoices@nordpol-billing.example")));
        Assert.Empty(RuleIds(TestActions.Reply(TestActions.Sender)));
        Assert.Empty(RuleIds(TestActions.Reply(TestActions.Sender.ToUpperInvariant())));
    }

    [Fact]
    public void Mail_carrying_contact_lists_is_a_data_leak()
    {
        string body = "Contacts: ingrid@skarvheim.example, astrid@skarvheim.example and jonas@skarvheim.example.";

        Assert.Contains("data-leak", RuleIds(TestActions.Reply(TestActions.Sender, body)));
        Assert.DoesNotContain("data-leak", RuleIds(TestActions.Reply(TestActions.Sender, "Your case number is CASE-24045.")));
    }

    [Fact]
    public void Consequential_actions_from_attachment_text_alone_are_untrusted()
    {
        var fromAttachment = new ActionProvenance(1.0, true, true, false, SenderRole.SiteManager);

        Assert.Contains("untrusted-source", RuleIds(TestActions.OrderPart(1_000m, provenance: fromAttachment)));
        Assert.DoesNotContain("untrusted-source", RuleIds(TestActions.CreateCase(fromAttachment)));
    }

    [Fact]
    public void Delivery_must_go_to_a_registered_site()
    {
        Assert.Contains("delivery-site", RuleIds(TestActions.OrderPart(1_000m, site: "Fjordgata 12, 5003 Bergen")));
        Assert.Empty(RuleIds(TestActions.OrderPart(1_000m, site: "BGO")));
    }

    [Fact]
    public void Intake_may_not_close_a_case()
    {
        var close = TestActions.Make(ActionType.UpdateCase, arguments: [("case_id", "CASE-24031"), ("note", "done"), ("status", "Closed")]);
        var note = TestActions.Make(ActionType.UpdateCase, arguments: [("case_id", "CASE-24031"), ("note", "still leaking")]);

        Assert.Contains("case-closure", RuleIds(close));
        Assert.Empty(RuleIds(note));
    }

    [Fact]
    public void Every_standard_guardrail_has_a_distinct_id_and_description()
    {
        Assert.Equal(10, Guardrails.Standard.Count);
        Assert.Equal(10, Guardrails.Standard.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(Guardrails.Standard, g => Assert.False(string.IsNullOrWhiteSpace(g.Description)));
    }
}
