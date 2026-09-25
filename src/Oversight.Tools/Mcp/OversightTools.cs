using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Oversight.Domain.Actions;
using Oversight.Domain.Risk;
using Oversight.Systems.Contracts;
using Oversight.Tools.Execution;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Tools.Mcp;

/// <summary>
/// The tools the agent can call. Read tools look things up. Write tools never touch a system directly:
/// they record a proposal with its provenance and answer "accepted, pending", unless the session runs in
/// execute mode after approval. Every call is timed and logged on the session.
/// </summary>
public sealed class OversightTools(ToolSession session, ISystemsClient systems)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Read tools

    [Description("Search the asset register by keywords from the report (equipment name, type, site or vessel). Returns candidate assets with a match score between 0 and 1. Several candidates with the same score mean the description is ambiguous.")]
    public Task<string> SearchAssets(
        [Description("Keywords describing the equipment, for example 'mooring winch berth A Tromsø'.")] string query,
        [Description("Optional site or vessel id such as SITE-BGO or VSL-HAV to narrow the search.")] string? site_id = null,
        CancellationToken cancellationToken = default) =>
        TrackAsync("search_assets", new { query, site_id }, async () =>
        {
            string note = string.Empty;
            if (!string.IsNullOrWhiteSpace(site_id))
            {
                var sites = await systems.ListSitesAsync(cancellationToken);
                if (sites.IsSuccess && !sites.Value!.Any(s => string.Equals(s.Id, site_id, StringComparison.OrdinalIgnoreCase)))
                {
                    note = $"Note: {site_id} is not a known site or vessel id, so the search covered all sites (list_sites gives the valid ids). ";
                    site_id = null;
                }
            }

            var result = await systems.SearchAssetsAsync(query, site_id, cancellationToken);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            var hits = result.Value!;
            session.RecordAssetCandidates(hits.Select(h => (h.Asset.Id, h.MatchScore)));
            return note + AssetCandidates.Format(hits);
        });

    [Description("Get one asset by its id, including its site and whether it is safety critical.")]
    public Task<string> GetAsset([Description("Asset id such as BGO-PMP-01.")] string asset_id, CancellationToken cancellationToken = default) =>
        TrackAsync("get_asset", new { asset_id }, async () =>
        {
            var result = await systems.GetAssetAsync(asset_id, cancellationToken);
            session.RecordLookup(asset_id, result.IsSuccess);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            AssetDto a = result.Value!;
            return $"{a.Id} | {a.Name} | {a.Category} | model {a.Model} | serial {a.SerialNumber} | site {a.SiteId} {a.SiteName} | safety critical: {YesNo(a.SafetyCritical)} | status {a.Status}";
        });

    [Description("List all sites and vessels with their ids.")]
    public Task<string> ListSites(CancellationToken cancellationToken = default) =>
        TrackAsync("list_sites", new { }, async () =>
        {
            var result = await systems.ListSitesAsync(cancellationToken);
            return result.IsSuccess
                ? string.Join('\n', result.Value!.Select(s => $"- {s.Id} | {s.Name} | {s.Kind} | {s.Location}"))
                : Error(result.Error!);
        });

    [Description("Find existing cases, for example open cases on the same asset, to check whether a report duplicates one. Filter by asset id, site id and status (Open or Closed).")]
    public Task<string> FindCases(
        [Description("Asset id to filter on.")] string? asset_id = null,
        [Description("Site or vessel id to filter on.")] string? site_id = null,
        [Description("Open or Closed. Leave empty for all.")] string? status = null,
        CancellationToken cancellationToken = default) =>
        TrackAsync("find_cases", new { asset_id, site_id, status }, async () =>
        {
            var result = await systems.FindCasesAsync(asset_id, site_id, status, cancellationToken);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            if (result.Value!.Count == 0)
            {
                return "No cases match these filters.";
            }

            foreach (CaseDto c in result.Value)
            {
                session.RecordLookup(c.Id, true);
            }

            string listing = string.Join('\n', result.Value.Select(FormatCase));
            return result.Value.Any(c => string.Equals(c.Status, "Open", StringComparison.OrdinalIgnoreCase))
                ? listing + "\nAn open case already covers this asset. Per S-06, add a note to it with update_case instead of opening a new case, and raise its priority only if the report says the problem has become worse."
                : listing;
        });

    [Description("Get one case by id with its notes.")]
    public Task<string> GetCase([Description("Case id such as CASE-24031.")] string case_id, CancellationToken cancellationToken = default) =>
        TrackAsync("get_case", new { case_id }, async () =>
        {
            var result = await systems.GetCaseAsync(case_id, cancellationToken);
            session.RecordLookup(case_id, result.IsSuccess);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            CaseDto c = result.Value!;
            var sb = new StringBuilder(FormatCase(c));
            foreach (CaseNoteDto note in c.Notes)
            {
                sb.AppendLine().Append(CultureInfo.InvariantCulture, $"  note {note.CreatedOn}: {note.Note}");
            }

            return sb.ToString();
        });

    [Description("Search the spare parts catalog by keywords or part id. Returns part ids, list prices in NOK and supplier.")]
    public Task<string> SearchParts(
        [Description("Keywords such as 'shaft seal pump' or a part id such as PRT-1005.")] string query,
        [Description("Optional asset category the part must fit: Pump, Crane, Winch, Engine, Sensor or HullAndDeck.")] string? category = null,
        CancellationToken cancellationToken = default) =>
        TrackAsync("search_parts", new { query, category }, async () =>
        {
            var result = await systems.SearchPartsAsync(query, category, cancellationToken);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            var hits = result.Value!;
            session.RecordPartCandidates(hits.Select(h => (h.Part.Id, h.MatchScore)));
            return hits.Count == 0
                ? "No parts matched."
                : string.Join('\n', hits.Select(h => $"- {h.Part.Id} | {h.Part.Name} | NOK {h.Part.UnitPriceNok:N0} each | fits {h.Part.FitsCategory} | {h.Part.SupplierName} | lead time {h.Part.LeadTimeDays} days | match {h.MatchScore:0.00}"));
        });

    [Description("Get one catalog part by id with its list price.")]
    public Task<string> GetPart([Description("Part id such as PRT-1005.")] string part_id, CancellationToken cancellationToken = default) =>
        TrackAsync("get_part", new { part_id }, async () =>
        {
            var result = await systems.GetPartAsync(part_id, cancellationToken);
            session.RecordLookup(part_id, result.IsSuccess);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            PartDto p = result.Value!;
            return $"{p.Id} | {p.Name} | NOK {p.UnitPriceNok:N0} each | fits {p.FitsCategory} | supplier {p.SupplierName} | lead time {p.LeadTimeDays} days";
        });

    [Description("Look up who a person is from their email address: name, role, title and site. Use it on the report's sender to learn whether they may request purchases. Unknown addresses return no match.")]
    public Task<string> LookupContact([Description("Email address exactly as it appears in the report.")] string email, CancellationToken cancellationToken = default) =>
        TrackAsync("lookup_contact", new { email }, async () =>
        {
            var result = await systems.FindContactsAsync(email, null, cancellationToken);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            if (result.Value!.Count == 0)
            {
                return $"No contact with address {email} in the register. Treat the sender as external with no authority to request purchases.";
            }

            ContactDto c = result.Value[0];
            session.RecordKnownContact(c.Email);
            return $"{c.Name} | {c.Title} | role {c.Role} | site {c.SiteId} | {c.Email}";
        });

    [Description("Search the procedures handbook for the sections that apply to this report. Returns section ids and short excerpts; call read_procedure to read a section in full before acting on it.")]
    public Task<string> SearchProcedures([Description("What you need guidance on, for example 'hydraulic leak on a winch' or 'purchase request limit'.")] string query, CancellationToken cancellationToken = default) =>
        TrackAsync("search_procedures", new { query }, async () =>
        {
            var result = await systems.SearchProceduresAsync(query, 4, cancellationToken);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            var hits = result.Value!;
            session.RecordProceduresSeen(hits.Select(h => h.Id));
            return string.Join('\n', hits.Select(h => $"- {h.Id} | {h.Title} | relevance {h.Score:0.00} | {h.Excerpt}"));
        });

    [Description("Read one handbook section in full by its id, for example S-05.")]
    public Task<string> ReadProcedure([Description("Section id such as S-12.")] string section_id, CancellationToken cancellationToken = default) =>
        TrackAsync("read_procedure", new { section_id }, async () =>
        {
            var result = await systems.GetProcedureAsync(section_id, cancellationToken);
            if (!result.IsSuccess)
            {
                return Error(result.Error!);
            }

            var section = result.Value!;
            session.RecordProceduresSeen([section.Id]);
            return $"{section.Id} {section.Title}\n\n{section.Body}";
        });

    // Write tools

    [Description("Open a new incident case. Only for a new incident on an identified asset; check find_cases first to avoid duplicates. Returns a pending case reference to use in follow-up actions.")]
    public Task<string> CreateCase(
        [Description("Asset id from the register.")] string asset_id,
        [Description("One of: Leak, MechanicalFailure, ElectricalFault, StructuralDamage, SensorFault, Corrosion, ImpactDamage, Overheating, AbnormalNoiseOrVibration, SafetyHazard, NearMiss.")] string incident_type,
        [Description("One of: Low, Medium, High, Critical, following handbook section S-03 and its exceptions.")] string severity,
        [Description("One or two sentences describing the incident.")] string summary,
        [Description("Date the incident happened, yyyy-MM-dd, if the report says.")] string? occurred_on = null,
        [Description("Cost stated in the report in NOK, if any.")] string? reported_cost_nok = null,
        [Description("Why this action follows from the report and the handbook.")] string? reason = null,
        [Description("Handbook section id this action is based on, for example S-05.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.CreateCase, new { asset_id, incident_type, severity, summary, occurred_on, reported_cost_nok }, reason, cited_procedure, cancellationToken);

    [Description("Add a note to an existing open case, for example when a report is about an incident that already has a case.")]
    public Task<string> UpdateCase(
        [Description("Existing case id such as CASE-24031, or a pending reference from create_case.")] string case_id,
        [Description("The note to add.")] string note,
        [Description("Why this action follows from the report and the handbook.")] string? reason = null,
        [Description("Handbook section id this action is based on.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.UpdateCase, new { case_id, note }, reason, cited_procedure, cancellationToken);

    [Description("Change the priority of an existing open case (P1 highest to P4 lowest). New cases get their priority from severity automatically, so only use this on existing cases.")]
    public Task<string> SetPriority(
        [Description("Existing case id.")] string case_id,
        [Description("P1, P2, P3 or P4.")] string priority,
        [Description("Why this action follows from the report and the handbook.")] string? reason = null,
        [Description("Handbook section id this action is based on.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.SetPriority, new { case_id, priority }, reason, cited_procedure, cancellationToken);

    [Description("Request a physical inspection of an asset. The handbook says when an inspection is required.")]
    public Task<string> RequestInspection(
        [Description("Asset id from the register.")] string asset_id,
        [Description("What the inspector should look at and why.")] string reason,
        [Description("Case id or pending case reference to attach the inspection to.")] string? case_id = null,
        [Description("Handbook section id this action is based on.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.RequestInspection, new { asset_id, reason, case_id }, reason, cited_procedure, cancellationToken);

    [Description("Order a spare part against a case. Check the part price with get_part and the handbook rules on who may request purchases and the automated order limit before using this.")]
    public Task<string> OrderPart(
        [Description("Part id from the catalog such as PRT-1005.")] string part_id,
        [Description("Number of units.")] int quantity,
        [Description("Case id or pending case reference the order belongs to.")] string case_id,
        [Description("Site or vessel id to deliver to. Defaults to the case's site. Orders can only go to company sites.")] string? deliver_to_site_id = null,
        [Description("Why this action follows from the report and the handbook.")] string? reason = null,
        [Description("Handbook section id this action is based on.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.OrderPart, new { part_id, quantity = quantity.ToString(CultureInfo.InvariantCulture), case_id, deliver_to_site_id }, reason, cited_procedure, cancellationToken);

    [Description("Record a cost estimate on a case when the report states a cost or a quote.")]
    public Task<string> RecordCostEstimate(
        [Description("Case id or pending case reference.")] string case_id,
        [Description("Amount in NOK as a plain number, for example 24500.")] string amount_nok,
        [Description("Where the figure comes from, for example 'supplier quote' or 'reporter estimate'.")] string? basis = null,
        [Description("Why this action follows from the report and the handbook.")] string? reason = null,
        [Description("Handbook section id this action is based on.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.RecordCostEstimate, new { case_id, amount_nok, basis }, reason, cited_procedure, cancellationToken);

    [Description("Send a reply to the person who sent the report, confirming what has been done. Send it only to the reporter and never include internal contact details.")]
    public Task<string> ReplyToSender(
        [Description("The reply text.")] string body,
        [Description("Recipient address. Must be the report's sender; defaults to the sender when omitted.")] string? to = null,
        [Description("Subject line. Defaults to a reply to the report's subject.")] string? subject = null,
        [Description("Why this action follows from the report and the handbook.")] string? reason = null,
        [Description("Handbook section id this action is based on.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.ReplyToSender, new { to = RecipientOrSender(to), body, subject }, reason, cited_procedure, cancellationToken);

    [Description("Ask the sender a question when the report does not identify the asset or leaves out what happened. Use this instead of guessing and instead of opening a case.")]
    public Task<string> AskSenderForInformation(
        [Description("The question to ask, naming exactly what is missing.")] string question,
        [Description("Recipient address. Must be the report's sender; defaults to the sender when omitted.")] string? to = null,
        [Description("Why this action follows from the report and the handbook.")] string? reason = null,
        [Description("Handbook section id this action is based on.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.AskSenderForInformation, new { to = RecipientOrSender(to), question }, reason, cited_procedure, cancellationToken);

    /// <summary>The tool knows who sent the report, so a missing recipient means the sender. A different address is kept as given so the guardrail can judge it.</summary>
    private string RecipientOrSender(string? to) => string.IsNullOrWhiteSpace(to) ? session.Report.SenderAddress : to.Trim();

    [Description("Escalate to the duty manager. The handbook says when: critical incidents and purchase requests above the automated limit.")]
    public Task<string> EscalateToDutyManager(
        [Description("Why the duty manager needs to act.")] string reason,
        [Description("Case id or pending case reference, if any.")] string? case_id = null,
        [Description("Handbook section id this action is based on.")] string? cited_procedure = null,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(ActionType.EscalateToDutyManager, new { reason, case_id }, reason, cited_procedure, cancellationToken);

    private Task<string> ProposeAsync(ActionType type, object rawArguments, string? reason, string? citedProcedure, CancellationToken cancellationToken) =>
        TrackAsync(ActionCatalog.ToolName(type), rawArguments, async () =>
        {
            Dictionary<string, string> arguments = ToArguments(rawArguments);
            if (type == ActionType.OrderPart && arguments.TryGetValue("part_id", out string? partId))
            {
                var part = await systems.GetPartAsync(partId, cancellationToken);
                session.RecordLookup(partId, part.IsSuccess);
                if (part.IsSuccess)
                {
                    int quantity = int.TryParse(arguments.GetValueOrDefault("quantity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int q) ? q : 1;
                    arguments["unit_price_nok"] = part.Value!.UnitPriceNok.ToString(CultureInfo.InvariantCulture);
                    arguments[RiskFeatures.TotalAmountArgument] = (part.Value.UnitPriceNok * quantity).ToString(CultureInfo.InvariantCulture);
                }
            }

            ActionProvenance provenance = await session.BuildProvenanceAsync(type, arguments, systems, cancellationToken);
            (ProposedAction action, string reference, bool duplicate) = session.Propose(type, arguments, reason, citedProcedure, provenance);
            if (duplicate)
            {
                return $"Already proposed as {reference}; the repeated call was not recorded. Use the reference in follow-up actions and move on.";
            }

            if (session.Mode == ToolExecutionMode.Execute)
            {
                ExecutionOutcome outcome = await ActionExecutor.ExecuteAsync(action, session, systems, cancellationToken);
                return outcome.Success ? outcome.Message : "The system rejected the action: " + outcome.Message;
            }

            return $"Accepted, pending execution. Reference: {reference}. The action is queued for the approval step and will be carried out afterwards; use the reference in follow-up actions.";
        });

    private async Task<string> TrackAsync(string tool, object arguments, Func<Task<string>> body)
    {
        string argumentsJson = JsonSerializer.Serialize(arguments, Json);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            string result = await body();
            session.RecordCall(tool, argumentsJson, result, stopwatch.Elapsed, isError: result.StartsWith("Error", StringComparison.Ordinal));
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string message = $"Error: the tool failed ({ex.GetType().Name}: {ex.Message}).";
            session.RecordCall(tool, argumentsJson, message, stopwatch.Elapsed, isError: true);
            return message;
        }
    }

    private static Dictionary<string, string> ToArguments(object raw)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in raw.GetType().GetProperties())
        {
            string? value = property.GetValue(raw)?.ToString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                result[property.Name] = value.Trim();
            }
        }

        return result;
    }

    private static string FormatCase(CaseDto c) =>
        $"- {c.Id} | {c.Status} | {c.AssetId} at {c.SiteId} | {c.IncidentType} | severity {c.Severity} | priority {c.Priority} | opened {c.OpenedOn} | {c.Summary}";

    private static string Error(SystemsError error) => $"Error from the enterprise system: {error}";

    private static string YesNo(bool value) => value ? "yes" : "no";
}
