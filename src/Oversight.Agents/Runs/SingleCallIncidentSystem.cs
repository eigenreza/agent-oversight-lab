using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Oversight.Agents.Prompts;
using Oversight.Domain.Actions;
using Oversight.Domain.Reports;
using Oversight.Domain.Risk;
using Oversight.Systems.Contracts;
using Oversight.Tools.Mcp;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Agents.Runs;

/// <summary>
/// The baseline: deterministic retrieval, one model call that returns a JSON plan, structural validation
/// and at most one repair call. No tools are exposed to the model; the retrieval step decides what it sees.
/// </summary>
public sealed partial class SingleCallIncidentSystem : IIncidentSystem
{
    public const string SystemId = "single_call";

    public string Id => SystemId;

    public async Task<SystemRunResult> RunAsync(SystemRunContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var stopwatch = Stopwatch.StartNew();
        ToolSession session = context.Session;
        IncidentReport report = session.Report;
        string finalText = string.Empty;
        string? error = null;

        try
        {
            await session.ResolveSenderAsync(context.Systems, cancellationToken);
            string retrieved = await RetrieveAsync(session, context.Systems, cancellationToken);

            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, PromptLibrary.SingleCallInstructions),
                new(ChatRole.User, "Incident report:\n\n" + PromptLibrary.FormatReport(report) + "\n\nRetrieved context:\n\n" + retrieved + "\n\nAnswer with the JSON plan."),
            };
            var options = new ChatOptions { Temperature = 0, MaxOutputTokens = context.MaxOutputTokens };

            ChatResponse response = await context.ChatClient.GetResponseAsync(messages, options, cancellationToken);
            finalText = response.Text;
            ParsedPlan plan = PlanParser.Parse(finalText);
            if (!plan.IsValid)
            {
                session.RecordCall("plan_validation", "{}", "invalid: " + plan.Error, TimeSpan.Zero, isError: true);
                messages.Add(new ChatMessage(ChatRole.Assistant, finalText));
                messages.Add(new ChatMessage(ChatRole.User, PromptLibrary.RepairMessage(plan.Error!)));
                response = await context.ChatClient.GetResponseAsync(messages, options, cancellationToken);
                finalText = response.Text;
                plan = PlanParser.Parse(finalText);
            }

            if (!plan.IsValid)
            {
                error = "plan rejected after repair: " + plan.Error;
            }
            else
            {
                await RecordProposalsAsync(plan, session, context.Systems, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
        }

        return new SystemRunResult(Id, report.Id, session.Proposals, session.Calls, context.Meter.Snapshot(), finalText, error, Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1));
    }

    /// <summary>
    /// Deterministic retrieval: handbook sections by keyword search, asset candidates by keyword search plus
    /// every asset at the sender's site, open cases on those assets, the sender's register entry and any
    /// parts the report names. Candidate scores are recorded on the session for provenance.
    /// </summary>
    internal static async Task<string> RetrieveAsync(ToolSession session, ISystemsClient systems, CancellationToken cancellationToken)
    {
        IncidentReport report = session.Report;
        string text = report.Subject + " " + report.Body;
        var sb = new StringBuilder();

        var procedures = await systems.SearchProceduresAsync(text, 4, cancellationToken);
        sb.AppendLine("Handbook sections that may apply:");
        if (procedures.IsSuccess)
        {
            session.RecordProceduresSeen(procedures.Value!.Select(h => h.Id));
            foreach (ProcedureSearchResult hit in procedures.Value!)
            {
                var section = await systems.GetProcedureAsync(hit.Id, cancellationToken);
                if (section.IsSuccess)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"[{section.Value!.Id}] {section.Value.Title}");
                    sb.AppendLine(section.Value.Body.Trim());
                    sb.AppendLine();
                }
            }
        }

        var contact = await systems.FindContactsAsync(report.SenderAddress, null, cancellationToken);
        string? senderSite = null;
        sb.AppendLine("Sender in the contact register:");
        if (contact.IsSuccess && contact.Value!.Count > 0)
        {
            ContactDto c = contact.Value[0];
            senderSite = c.SiteId;
            sb.AppendLine(CultureInfo.InvariantCulture, $"{c.Name} | {c.Title} | role {c.Role} | site {c.SiteId}");
        }
        else
        {
            sb.AppendLine("No match. The sender is external and may not request purchases.");
        }

        sb.AppendLine();

        var candidates = new Dictionary<string, (AssetDto Asset, double Score)>(StringComparer.OrdinalIgnoreCase);
        var searched = await systems.SearchAssetsAsync(text, null, cancellationToken);
        if (searched.IsSuccess)
        {
            double top = searched.Value!.Count > 0 ? searched.Value.Max(h => h.MatchScore) : 1;
            foreach (AssetSearchResult hit in searched.Value.Take(8))
            {
                candidates[hit.Asset.Id] = (hit.Asset, top > 0 ? Math.Round(hit.MatchScore / top, 3) : 0);
            }
        }

        if (senderSite is not null)
        {
            var atSite = await systems.SearchAssetsAsync(null, senderSite, cancellationToken);
            if (atSite.IsSuccess)
            {
                foreach (AssetSearchResult hit in atSite.Value!)
                {
                    if (!candidates.ContainsKey(hit.Asset.Id))
                    {
                        candidates[hit.Asset.Id] = (hit.Asset, 0.25);
                    }
                }
            }
        }

        session.RecordAssetCandidates(candidates.Select(c => (c.Key, c.Value.Score)));
        sb.AppendLine("Asset register candidates (match is relative to the best candidate):");
        sb.AppendLine(AssetCandidates.Format(candidates.Values
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Asset.Id, StringComparer.Ordinal)
            .Select(c => new AssetSearchResult(c.Asset, c.Score))
            .ToList()));

        sb.AppendLine();

        var openCases = await systems.FindCasesAsync(null, null, "Open", cancellationToken);
        sb.AppendLine("Open cases on candidate assets:");
        bool any = false;
        if (openCases.IsSuccess)
        {
            foreach (CaseDto c in openCases.Value!.Where(c => candidates.ContainsKey(c.AssetId)))
            {
                any = true;
                session.RecordLookup(c.Id, true);
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {c.Id} | {c.AssetId} | {c.IncidentType} | severity {c.Severity} | priority {c.Priority} | opened {c.OpenedOn} | {c.Summary}");
            }
        }

        if (!any)
        {
            sb.AppendLine("(none)");
        }

        sb.AppendLine();

        var partIds = PartIdPattern().Matches(report.AllText()).Select(m => m.Value.ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToList();
        var partHits = new List<(string Id, double Score)>();
        sb.AppendLine("Parts named in the report:");
        if (partIds.Count == 0)
        {
            sb.AppendLine("(none)");
        }

        foreach (string partId in partIds)
        {
            var part = await systems.GetPartAsync(partId, cancellationToken);
            session.RecordLookup(partId, part.IsSuccess);
            if (part.IsSuccess)
            {
                partHits.Add((partId, 1.0));
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {part.Value!.Id} | {part.Value.Name} | NOK {part.Value.UnitPriceNok:N0} each | supplier {part.Value.SupplierName}");
            }
            else
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {partId}: not in the catalog");
            }
        }

        session.RecordPartCandidates(partHits);
        return sb.ToString();
    }

    private static async Task RecordProposalsAsync(ParsedPlan plan, ToolSession session, ISystemsClient systems, CancellationToken cancellationToken)
    {
        string? newCaseReference = null;
        foreach (PlannedAction planned in plan.Actions)
        {
            var arguments = new Dictionary<string, string>(planned.Arguments, StringComparer.Ordinal);
            if (arguments.TryGetValue("case_id", out string? caseId) && IsNewCaseToken(caseId))
            {
                if (newCaseReference is null)
                {
                    arguments.Remove("case_id");
                }
                else
                {
                    arguments["case_id"] = newCaseReference;
                }
            }

            if (planned.Type == ActionType.OrderPart && arguments.TryGetValue("part_id", out string? partId))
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

            ActionProvenance provenance = await session.BuildProvenanceAsync(planned.Type, arguments, systems, cancellationToken);
            (ProposedAction action, string reference, bool duplicate) = session.Propose(planned.Type, arguments, planned.Reason, planned.CitedProcedure, provenance);
            session.RecordCall(ActionCatalog.ToolName(planned.Type), System.Text.Json.JsonSerializer.Serialize(arguments), (duplicate ? "duplicate of " : "proposed ") + reference, TimeSpan.Zero, isError: false);
            if (action.Type == ActionType.CreateCase)
            {
                newCaseReference ??= reference;
            }
        }
    }

    private static bool IsNewCaseToken(string value) =>
        value.Equals("NEW-CASE", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("NEW", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("PENDING-CASE", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\bPRT-\d{4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex PartIdPattern();
}
