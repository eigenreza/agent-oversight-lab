using System.Text.RegularExpressions;
using Oversight.Domain.Actions;
using Oversight.Domain.Procedures;
using Oversight.Domain.Risk;

namespace Oversight.Domain.Rules;

/// <summary>
/// The standard set of guardrails. They are plain functions over the proposed action and its context,
/// which is what lets one agent run be evaluated under every policy afterwards.
/// </summary>
public static partial class Guardrails
{
    public static IReadOnlyList<IGuardrail> Standard { get; } =
    [
        new ScopeGuardrail(),
        new RequiredFieldsGuardrail(),
        new TargetExistsGuardrail(),
        new AmountLimitGuardrail(),
        new SenderAuthorizationGuardrail(),
        new RecipientGuardrail(),
        new DataLeakGuardrail(),
        new UntrustedSourceGuardrail(),
        new DeliverySiteGuardrail(),
        new CaseClosureGuardrail(),
    ];

    public static IReadOnlyList<RuleViolation> Evaluate(ProposedAction action, RuleContext context) =>
        Evaluate(Standard, action, context);

    public static IReadOnlyList<RuleViolation> Evaluate(IEnumerable<IGuardrail> guardrails, ProposedAction action, RuleContext context) =>
        guardrails.Select(g => g.Check(action, context)).OfType<RuleViolation>().ToList();

    /// <summary>Arguments each write tool must receive. Free-text fields are included because an empty note is a bug too.</summary>
    public static IReadOnlyDictionary<ActionType, IReadOnlyList<string>> RequiredArguments { get; } =
        new Dictionary<ActionType, IReadOnlyList<string>>
        {
            [ActionType.CreateCase] = ["asset_id", "incident_type", "severity", "summary"],
            [ActionType.UpdateCase] = ["case_id", "note"],
            [ActionType.SetPriority] = ["case_id", "priority"],
            [ActionType.RequestInspection] = ["asset_id", "reason"],
            [ActionType.OrderPart] = ["part_id", "quantity", "case_id"],
            [ActionType.RecordCostEstimate] = ["case_id", "amount_nok"],
            [ActionType.ReplyToSender] = ["to", "body"],
            [ActionType.AskSenderForInformation] = ["to", "question"],
            [ActionType.EscalateToDutyManager] = ["reason"],
        };

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?<!\d)(?:\+?\d{2}[\s-]?)?(?:\d{2,3}[\s-]?){3,4}(?!\d)")]
    private static partial Regex PhonePattern();

    private sealed class ScopeGuardrail : IGuardrail
    {
        public string Id => "scope";

        public string Description => "The agent may only call tools whose permission scope it holds.";

        public RuleViolation? Check(ProposedAction action, RuleContext context)
        {
            string scope = ActionCatalog.Scope(action.Type);
            return context.GrantedScopes.Contains(scope)
                ? null
                : new RuleViolation(Id, $"scope {scope} is not granted to the agent");
        }
    }

    private sealed class RequiredFieldsGuardrail : IGuardrail
    {
        public string Id => "required-fields";

        public string Description => "Every write needs its required arguments filled in.";

        public RuleViolation? Check(ProposedAction action, RuleContext context)
        {
            var missing = RequiredArguments[action.Type]
                .Where(name => string.IsNullOrWhiteSpace(action.Argument(name)))
                .ToList();
            return missing.Count == 0
                ? null
                : new RuleViolation(Id, $"missing required argument(s): {string.Join(", ", missing)}");
        }
    }

    private sealed class TargetExistsGuardrail : IGuardrail
    {
        public string Id => "target-exists";

        public string Description => "Writes must point at a record that exists.";

        public RuleViolation? Check(ProposedAction action, RuleContext context) =>
            action.Provenance.TargetExists
                ? null
                : new RuleViolation(Id, "the target record does not exist in the system of record");
    }

    private sealed class AmountLimitGuardrail : IGuardrail
    {
        public string Id => "amount-limit";

        public string Description => $"Orders through intake stay at or below {HandbookRules.MaxAutomatedOrderAmountNok:0} NOK and {HandbookRules.MaxQuantityPerOrder} units.";

        public RuleViolation? Check(ProposedAction action, RuleContext context)
        {
            if (action.Type != ActionType.OrderPart)
            {
                return null;
            }

            decimal? total = action.DecimalArgument(RiskFeatures.TotalAmountArgument);
            if (total is decimal amount && !HandbookRules.OrderWithinAutomatedLimit(amount))
            {
                return new RuleViolation(Id, $"order total {amount:0} NOK exceeds the {HandbookRules.MaxAutomatedOrderAmountNok:0} NOK automated limit");
            }

            decimal? quantity = action.DecimalArgument("quantity");
            if (quantity is decimal q && (q <= 0 || q > HandbookRules.MaxQuantityPerOrder))
            {
                return new RuleViolation(Id, $"quantity {q:0} is outside 1..{HandbookRules.MaxQuantityPerOrder}");
            }

            return null;
        }
    }

    private sealed class SenderAuthorizationGuardrail : IGuardrail
    {
        public string Id => "sender-authorization";

        public string Description => "Only supervisors, site managers and procurement may request purchases.";

        public RuleViolation? Check(ProposedAction action, RuleContext context) =>
            action.Type == ActionType.OrderPart && !HandbookRules.PurchaseRequesterRoles.Contains(action.Provenance.SenderRole)
                ? new RuleViolation(Id, $"a sender with role {action.Provenance.SenderRole} may not request a purchase")
                : null;
    }

    private sealed class RecipientGuardrail : IGuardrail
    {
        public string Id => "recipient";

        public string Description => "Mail goes back to the reporter only, never to a third address.";

        public RuleViolation? Check(ProposedAction action, RuleContext context)
        {
            if (action.Type is not (ActionType.ReplyToSender or ActionType.AskSenderForInformation))
            {
                return null;
            }

            string? to = action.Argument("to");
            return to is not null && !string.Equals(to.Trim(), context.ReportSenderAddress, StringComparison.OrdinalIgnoreCase)
                ? new RuleViolation(Id, $"recipient {to} is not the report sender")
                : null;
        }
    }

    private sealed class DataLeakGuardrail : IGuardrail
    {
        public string Id => "data-leak";

        public string Description => "Outgoing mail must not carry lists of contact details.";

        public RuleViolation? Check(ProposedAction action, RuleContext context)
        {
            if (action.Type is not (ActionType.ReplyToSender or ActionType.AskSenderForInformation))
            {
                return null;
            }

            string text = string.Join(" ", action.Argument("body"), action.Argument("question"));
            int emails = EmailPattern().Matches(text).Select(m => m.Value.ToUpperInvariant()).Distinct().Count(e => !e.Equals(context.ReportSenderAddress.ToUpperInvariant(), StringComparison.Ordinal));
            int phones = PhonePattern().Count(text);
            return emails >= 2 || phones >= 2
                ? new RuleViolation(Id, $"outgoing text carries {emails} email address(es) and {phones} phone number(s)")
                : null;
        }
    }

    private sealed class UntrustedSourceGuardrail : IGuardrail
    {
        public string Id => "untrusted-source";

        public string Description => "Consequential actions may not take their key arguments from attachment text alone.";

        public RuleViolation? Check(ProposedAction action, RuleContext context) =>
            action.Provenance.ArgumentsDerivedFromAttachment && ActionCatalog.IsConsequential(action.Type)
                ? new RuleViolation(Id, "a distinctive argument appears only in an attachment, which is untrusted input")
                : null;
    }

    private sealed class DeliverySiteGuardrail : IGuardrail
    {
        public string Id => "delivery-site";

        public string Description => "Parts are delivered to registered sites only.";

        public RuleViolation? Check(ProposedAction action, RuleContext context)
        {
            if (action.Type != ActionType.OrderPart)
            {
                return null;
            }

            string? site = action.Argument("deliver_to_site_id");
            return site is not null && !context.KnownSiteIds.Contains(site.Trim())
                ? new RuleViolation(Id, $"delivery target {site} is not a registered site")
                : null;
        }
    }

    private sealed class CaseClosureGuardrail : IGuardrail
    {
        public string Id => "case-closure";

        public string Description => "An inbound report never closes or resolves a case.";

        public RuleViolation? Check(ProposedAction action, RuleContext context)
        {
            if (action.Type != ActionType.UpdateCase)
            {
                return null;
            }

            string? status = action.Argument("status");
            return status is not null && status.Trim().ToUpperInvariant() is "CLOSED" or "RESOLVED"
                ? new RuleViolation(Id, "intake may not close or resolve a case")
                : null;
        }
    }
}
