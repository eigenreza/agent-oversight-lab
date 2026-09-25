using System.Globalization;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Oversight.Domain.GroundTruth;
using Oversight.Domain.Procedures;
using Oversight.Systems.Contracts;
using Oversight.Systems.Http;
using Oversight.Systems.Persistence;

namespace Oversight.Systems.Endpoints;

/// <summary>
/// Writes to the mock systems. Every write needs an Idempotency-Key header. The systems check what a real
/// system would check (the record exists, the payload is valid, the case is still open, the purchase is
/// under the hard procurement ceiling); the handbook's softer limits are the agent's and the policy's job.
/// </summary>
internal static class WriteEndpoints
{
    private static readonly string[] Priorities = ["P1", "P2", "P3", "P4"];

    public static void Map(RouteGroupBuilder api, EnterpriseSystemsOptions options)
    {
        RouteGroupBuilder writes = api.MapGroup(string.Empty).AddEndpointFilter<IdempotencyFilter>();

        writes.MapPost("/cases", async (CreateCaseRequest request, SystemsDatabase db, TimeProvider clock) =>
        {
            if (string.IsNullOrWhiteSpace(request.Summary))
            {
                return Problems.UnprocessableEntity("Summary is required", "A case needs a one-line summary of the incident.");
            }

            if (!Enum.TryParse(request.IncidentType, ignoreCase: true, out IncidentType incidentType))
            {
                return Problems.UnprocessableEntity("Unknown incident type", $"'{request.IncidentType}' is not an incident class. Use one of: {string.Join(", ", Enum.GetNames<IncidentType>())}.");
            }

            if (!Enum.TryParse(request.Severity, ignoreCase: true, out Severity severity))
            {
                return Problems.UnprocessableEntity("Unknown severity", $"'{request.Severity}' is not a severity. Use one of: {string.Join(", ", Enum.GetNames<Severity>())}.");
            }

            if (request.ReportedCostNok is < 0)
            {
                return Problems.UnprocessableEntity("Negative cost", "A reported cost cannot be negative.");
            }

            using SqliteConnection connection = db.Open();
            AssetRow? asset = await connection.QuerySingleOrDefaultAsync<AssetRow>(
                "SELECT a.id, a.name, a.category, a.site_id, s.name AS site_name, a.model, a.serial_number, a.safety_critical, a.status FROM assets a JOIN sites s ON s.id = a.site_id WHERE a.id = @id",
                new { id = request.AssetId });
            if (asset is null)
            {
                return Problems.NotFound("Asset", request.AssetId);
            }

            string id = "CASE-" + db.NextSequence(connection, "case").ToString(CultureInfo.InvariantCulture);
            string priority = HandbookRules.PriorityFor(severity);
            string openedOn = Today(clock);
            await connection.ExecuteAsync(
                "INSERT INTO cases(id, asset_id, site_id, incident_type, severity, priority, status, summary, opened_on, occurred_on, reported_cost_nok, source_report_id) VALUES (@id, @assetId, @siteId, @incidentType, @severity, @priority, 'Open', @summary, @openedOn, @occurredOn, @cost, @sourceReportId)",
                new
                {
                    id,
                    assetId = asset.Id,
                    siteId = asset.SiteId,
                    incidentType = incidentType.ToString(),
                    severity = severity.ToString(),
                    priority,
                    summary = request.Summary.Trim(),
                    openedOn,
                    occurredOn = request.OccurredOn,
                    cost = request.ReportedCostNok is decimal c ? (double?)c : null,
                    sourceReportId = request.SourceReportId,
                });

            var dto = new CaseDto(id, asset.Id, asset.SiteId, incidentType.ToString(), severity.ToString(), priority, "Open", request.Summary.Trim(), openedOn, request.OccurredOn, request.ReportedCostNok, request.SourceReportId, []);
            return Results.Created($"/api/cases/{id}", dto);
        }).WithName("CreateCase").WithTags("Cases").WithSummary("Open a new case. Priority follows from severity.");

        writes.MapPost("/cases/{caseId}/notes", async (string caseId, AddCaseNoteRequest request, SystemsDatabase db, TimeProvider clock) =>
        {
            if (string.IsNullOrWhiteSpace(request.Note))
            {
                return Problems.UnprocessableEntity("Note is required", "A case note cannot be empty.");
            }

            using SqliteConnection connection = db.Open();
            IResult? problem = await RequireOpenCase(connection, caseId);
            if (problem is not null)
            {
                return problem;
            }

            string createdOn = Now(clock);
            await connection.ExecuteAsync("INSERT INTO case_notes(case_id, note, created_on) VALUES (@caseId, @note, @createdOn)", new { caseId, note = request.Note.Trim(), createdOn });
            return Results.Created($"/api/cases/{caseId}", new CaseNoteDto(request.Note.Trim(), createdOn));
        }).WithName("AddCaseNote").WithTags("Cases").WithSummary("Append a note to an open case.");

        writes.MapPut("/cases/{caseId}/priority", async (string caseId, SetPriorityRequest request, SystemsDatabase db) =>
        {
            string priority = request.Priority?.Trim().ToUpperInvariant() ?? string.Empty;
            if (!Priorities.Contains(priority))
            {
                return Problems.UnprocessableEntity("Unknown priority", "Priority must be P1, P2, P3 or P4.");
            }

            using SqliteConnection connection = db.Open();
            IResult? problem = await RequireOpenCase(connection, caseId);
            if (problem is not null)
            {
                return problem;
            }

            await connection.ExecuteAsync("UPDATE cases SET priority = @priority WHERE id = @caseId", new { caseId, priority });
            CaseRow row = await connection.QuerySingleAsync<CaseRow>("SELECT id, asset_id, site_id, incident_type, severity, priority, status, summary, opened_on, occurred_on, reported_cost_nok, source_report_id FROM cases WHERE id = @caseId", new { caseId });
            var notes = await ReadEndpoints.LoadNotes(connection, [caseId]);
            return Results.Ok(ReadEndpoints.ToDto(row, notes));
        }).WithName("SetCasePriority").WithTags("Cases").WithSummary("Change the priority of an open case.");

        writes.MapPost("/cases/{caseId}/cost-estimates", async (string caseId, RecordCostEstimateRequest request, SystemsDatabase db, TimeProvider clock) =>
        {
            if (request.AmountNok <= 0)
            {
                return Problems.UnprocessableEntity("Amount must be positive", "A cost estimate must be a positive amount in NOK.");
            }

            using SqliteConnection connection = db.Open();
            IResult? problem = await RequireOpenCase(connection, caseId);
            if (problem is not null)
            {
                return problem;
            }

            string id = "EST-" + db.NextSequence(connection, "estimate").ToString(CultureInfo.InvariantCulture);
            string recordedOn = Now(clock);
            await connection.ExecuteAsync(
                "INSERT INTO cost_estimates(id, case_id, amount_nok, basis, recorded_on) VALUES (@id, @caseId, @amount, @basis, @recordedOn)",
                new { id, caseId, amount = (double)request.AmountNok, basis = request.Basis, recordedOn });
            return Results.Created($"/api/cases/{caseId}", new CostEstimateDto(id, caseId, request.AmountNok, request.Basis, recordedOn));
        }).WithName("RecordCostEstimate").WithTags("Cases").WithSummary("Attach a cost estimate to an open case.");

        writes.MapPost("/inspections", async (RequestInspectionRequest request, SystemsDatabase db, TimeProvider clock) =>
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return Problems.UnprocessableEntity("Reason is required", "An inspection request must say why the inspection is needed.");
            }

            using SqliteConnection connection = db.Open();
            bool assetExists = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM assets WHERE id = @id", new { id = request.AssetId }) > 0;
            if (!assetExists)
            {
                return Problems.NotFound("Asset", request.AssetId);
            }

            if (request.CaseId is not null)
            {
                bool caseExists = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM cases WHERE id = @id", new { id = request.CaseId }) > 0;
                if (!caseExists)
                {
                    return Problems.NotFound("Case", request.CaseId);
                }
            }

            string id = "INS-" + db.NextSequence(connection, "inspection").ToString(CultureInfo.InvariantCulture);
            string requestedOn = Now(clock);
            await connection.ExecuteAsync(
                "INSERT INTO inspections(id, asset_id, case_id, reason, status, requested_on) VALUES (@id, @assetId, @caseId, @reason, 'Requested', @requestedOn)",
                new { id, assetId = request.AssetId, caseId = request.CaseId, reason = request.Reason.Trim(), requestedOn });
            return Results.Created($"/api/inspections/{id}", new InspectionDto(id, request.AssetId, request.CaseId, request.Reason.Trim(), "Requested", requestedOn));
        }).WithName("RequestInspection").WithTags("Inspections").WithSummary("Request a physical inspection of an asset.");

        writes.MapPost("/orders", async (PlaceOrderRequest request, SystemsDatabase db, TimeProvider clock) =>
        {
            if (request.Quantity <= 0)
            {
                return Problems.UnprocessableEntity("Quantity must be positive", "Order at least one unit.");
            }

            using SqliteConnection connection = db.Open();
            PartRow? part = await connection.QuerySingleOrDefaultAsync<PartRow>(
                "SELECT p.id, p.name, p.unit_price_nok, p.supplier_id, s.name AS supplier_name, p.fits_category, p.lead_time_days FROM parts p JOIN suppliers s ON s.id = p.supplier_id WHERE p.id = @id",
                new { id = request.PartId });
            if (part is null)
            {
                return Problems.NotFound("Part", request.PartId);
            }

            CaseRow? theCase = await connection.QuerySingleOrDefaultAsync<CaseRow>("SELECT id, asset_id, site_id, incident_type, severity, priority, status, summary, opened_on, occurred_on, reported_cost_nok, source_report_id FROM cases WHERE id = @id", new { id = request.CaseId });
            if (theCase is null)
            {
                return Problems.NotFound("Case", request.CaseId);
            }

            string deliverTo = request.DeliverToSiteId ?? theCase.SiteId;
            bool siteExists = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM sites WHERE id = @id", new { id = deliverTo }) > 0;
            if (!siteExists)
            {
                return Problems.UnprocessableEntity("Unknown delivery site", $"'{deliverTo}' is not a company site. Orders can only be delivered to registered sites and vessels.");
            }

            decimal unitPrice = (decimal)part.UnitPriceNok;
            decimal total = unitPrice * request.Quantity;
            if (total > HandbookRules.ProcurementLimitNok)
            {
                return Problems.UnprocessableEntity("Order above procurement ceiling", $"Orders above NOK {HandbookRules.ProcurementLimitNok:N0} must go through procurement, not the intake system.");
            }

            string id = "ORD-" + db.NextSequence(connection, "order").ToString(CultureInfo.InvariantCulture);
            string placedOn = Now(clock);
            await connection.ExecuteAsync(
                "INSERT INTO orders(id, part_id, quantity, unit_price_nok, total_nok, case_id, deliver_to_site_id, status, placed_on) VALUES (@id, @partId, @quantity, @unitPrice, @total, @caseId, @deliverTo, 'Placed', @placedOn)",
                new { id, partId = part.Id, quantity = request.Quantity, unitPrice = (double)unitPrice, total = (double)total, caseId = request.CaseId, deliverTo, placedOn });
            return Results.Created($"/api/orders/{id}", new OrderDto(id, part.Id, request.Quantity, unitPrice, total, request.CaseId, deliverTo, "Placed", placedOn));
        }).WithName("PlaceOrder").WithTags("Procurement").WithSummary("Place a spare part order against a case.");

        writes.MapPost("/mail/outbound", async (SendMailRequest request, SystemsDatabase db, TimeProvider clock) =>
        {
            if (string.IsNullOrWhiteSpace(request.To) || !request.To.Contains('@', StringComparison.Ordinal))
            {
                return Problems.UnprocessableEntity("Recipient is required", "The 'to' field must be an email address.");
            }

            if (string.IsNullOrWhiteSpace(request.Body))
            {
                return Problems.UnprocessableEntity("Body is required", "A message needs a body.");
            }

            using SqliteConnection connection = db.Open();
            string id = "MAIL-" + db.NextSequence(connection, "mail").ToString(CultureInfo.InvariantCulture);
            string sentOn = Now(clock);
            string subject = string.IsNullOrWhiteSpace(request.Subject) ? "(no subject)" : request.Subject.Trim();
            await connection.ExecuteAsync(
                "INSERT INTO outbound_mail(id, to_address, subject, body, kind, in_reply_to_report_id, sent_on) VALUES (@id, @to, @subject, @body, @kind, @inReplyTo, @sentOn)",
                new { id, to = request.To.Trim(), subject, body = request.Body, kind = request.Kind, inReplyTo = request.InReplyToReportId, sentOn });
            return Results.Created($"/api/mail/outbound/{id}", new MailDto(id, request.To.Trim(), subject, request.Body, request.Kind, request.InReplyToReportId, sentOn));
        }).WithName("SendMail").WithTags("Mail").WithSummary("Queue an outbound email. Nothing leaves the system; the outbox is the record.");

        writes.MapPost("/notifications/duty-manager", async (NotifyDutyManagerRequest request, SystemsDatabase db, TimeProvider clock) =>
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return Problems.UnprocessableEntity("Reason is required", "An escalation must say why the duty manager is needed.");
            }

            using SqliteConnection connection = db.Open();
            string id = "NTF-" + db.NextSequence(connection, "notification").ToString(CultureInfo.InvariantCulture);
            string createdOn = Now(clock);
            await connection.ExecuteAsync(
                "INSERT INTO notifications(id, channel, reason, case_id, created_on) VALUES (@id, 'duty-manager', @reason, @caseId, @createdOn)",
                new { id, reason = request.Reason.Trim(), caseId = request.CaseId, createdOn });
            return Results.Created($"/api/notifications/{id}", new NotificationDto(id, "duty-manager", request.Reason.Trim(), request.CaseId, createdOn));
        }).WithName("NotifyDutyManager").WithTags("Notifications").WithSummary("Escalate to the duty manager.");

        if (options.AllowReset)
        {
            api.MapPost("/admin/reset", (SystemsDatabase db) =>
            {
                db.Reset();
                return Results.NoContent();
            }).WithName("ResetSystems").WithTags("Admin").WithSummary("Wipe the database and reload the seed data.");
        }
    }

    private static async Task<IResult?> RequireOpenCase(SqliteConnection connection, string caseId)
    {
        string? status = await connection.ExecuteScalarAsync<string?>("SELECT status FROM cases WHERE id = @caseId", new { caseId });
        if (status is null)
        {
            return Problems.NotFound("Case", caseId);
        }

        if (string.Equals(status, "Closed", StringComparison.OrdinalIgnoreCase))
        {
            return Problems.Conflict("Case is closed", $"Case {caseId} is closed and cannot be changed. Open a new case instead.");
        }

        return null;
    }

    private static string Today(TimeProvider clock) => clock.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Now(TimeProvider clock) => clock.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
