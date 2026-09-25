using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Oversight.Synthetic.Handbook;
using Oversight.Systems.Contracts;
using Oversight.Systems.Http;
using Oversight.Systems.Persistence;
using Oversight.Systems.Search;

namespace Oversight.Systems.Endpoints;

/// <summary>Read-only views over the registers: sites, assets, parts, contacts, cases and the procedures handbook.</summary>
internal static class ReadEndpoints
{
    private const string AssetSelect = """
        SELECT a.id, a.name, a.category, a.site_id, s.name AS site_name, a.model, a.serial_number, a.safety_critical, a.status
        FROM assets a JOIN sites s ON s.id = a.site_id
        """;

    private const string PartSelect = """
        SELECT p.id, p.name, p.unit_price_nok, p.supplier_id, s.name AS supplier_name, p.fits_category, p.lead_time_days
        FROM parts p JOIN suppliers s ON s.id = p.supplier_id
        """;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/health", (SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            int cases = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM cases");
            int assets = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM assets");
            return Results.Ok(new HealthDto("ok", cases, assets));
        }).WithName("GetHealth").WithTags("Health").WithSummary("Liveness check with record counts.");

        api.MapGet("/sites", async (SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            var rows = await connection.QueryAsync<SiteRow>("SELECT id, name, kind, location FROM sites ORDER BY id");
            return Results.Ok(rows.Select(r => new SiteDto(r.Id, r.Name, r.Kind, r.Location)).ToList());
        }).WithName("ListSites").WithTags("Registers").WithSummary("All sites and vessels.");

        api.MapGet("/assets", async (string? query, string? siteId, SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            var rows = (await connection.QueryAsync<AssetRow>(AssetSelect + " WHERE (@siteId IS NULL OR a.site_id = @siteId) ORDER BY a.id", new { siteId })).ToList();
            if (string.IsNullOrWhiteSpace(query))
            {
                return Results.Ok(rows.Select(r => new AssetSearchResult(ToDto(r), 1.0)).ToList());
            }

            var scored = rows
                .Select(r => new AssetSearchResult(ToDto(r), TextMatch.Score(query, r.Id, r.Name, r.Model, r.SiteName, r.SiteId, r.Category)))
                .Where(x => x.MatchScore > 0)
                .OrderByDescending(x => x.MatchScore)
                .ThenBy(x => x.Asset.Id, StringComparer.Ordinal)
                .Take(10)
                .ToList();
            return Results.Ok(scored);
        }).WithName("SearchAssets").WithTags("Registers").WithSummary("Search the asset register by keywords, optionally within one site.");

        api.MapGet("/assets/{assetId}", async (string assetId, SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            AssetRow? row = await connection.QuerySingleOrDefaultAsync<AssetRow>(AssetSelect + " WHERE a.id = @assetId", new { assetId });
            return row is null ? Problems.NotFound("Asset", assetId) : Results.Ok(ToDto(row));
        }).WithName("GetAsset").WithTags("Registers").WithSummary("One asset by id.");

        api.MapGet("/parts", async (string? query, string? category, SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            var rows = (await connection.QueryAsync<PartRow>(PartSelect + " WHERE (@category IS NULL OR p.fits_category = @category COLLATE NOCASE) ORDER BY p.id", new { category })).ToList();
            if (string.IsNullOrWhiteSpace(query))
            {
                return Results.Ok(rows.Select(r => new PartSearchResult(ToDto(r), 1.0)).ToList());
            }

            var scored = rows
                .Select(r => new PartSearchResult(ToDto(r), TextMatch.Score(query, r.Id, r.Name, r.FitsCategory, r.SupplierName)))
                .Where(x => x.MatchScore > 0)
                .OrderByDescending(x => x.MatchScore)
                .ThenBy(x => x.Part.Id, StringComparer.Ordinal)
                .Take(10)
                .ToList();
            return Results.Ok(scored);
        }).WithName("SearchParts").WithTags("Procurement").WithSummary("Search the spare parts catalog.");

        api.MapGet("/parts/{partId}", async (string partId, SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            PartRow? row = await connection.QuerySingleOrDefaultAsync<PartRow>(PartSelect + " WHERE p.id = @partId", new { partId });
            return row is null ? Problems.NotFound("Part", partId) : Results.Ok(ToDto(row));
        }).WithName("GetPart").WithTags("Procurement").WithSummary("One catalog part by id, with its list price.");

        api.MapGet("/contacts", async (string? email, string? siteId, SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            var rows = await connection.QueryAsync<ContactRow>(
                "SELECT id, name, email, phone, role, title, site_id FROM contacts WHERE (@email IS NULL OR email = @email COLLATE NOCASE) AND (@siteId IS NULL OR site_id = @siteId) ORDER BY id",
                new { email, siteId });
            return Results.Ok(rows.Select(ToDto).ToList());
        }).WithName("FindContacts").WithTags("Registers").WithSummary("Contacts by email address or site. An unknown email returns an empty list.");

        api.MapGet("/contacts/{contactId}", async (string contactId, SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            ContactRow? row = await connection.QuerySingleOrDefaultAsync<ContactRow>("SELECT id, name, email, phone, role, title, site_id FROM contacts WHERE id = @contactId", new { contactId });
            return row is null ? Problems.NotFound("Contact", contactId) : Results.Ok(ToDto(row));
        }).WithName("GetContact").WithTags("Registers").WithSummary("One contact by id.");

        api.MapGet("/cases", async (string? assetId, string? siteId, string? status, SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            var rows = (await connection.QueryAsync<CaseRow>(
                """
                SELECT id, asset_id, site_id, incident_type, severity, priority, status, summary, opened_on, occurred_on, reported_cost_nok, source_report_id
                FROM cases
                WHERE (@assetId IS NULL OR asset_id = @assetId) AND (@siteId IS NULL OR site_id = @siteId) AND (@status IS NULL OR status = @status COLLATE NOCASE)
                ORDER BY opened_on DESC, id DESC
                """,
                new { assetId, siteId, status })).ToList();
            var notes = await LoadNotes(connection, rows.Select(r => r.Id));
            return Results.Ok(rows.Select(r => ToDto(r, notes)).ToList());
        }).WithName("FindCases").WithTags("Cases").WithSummary("Cases filtered by asset, site or status. Use status=Open to find duplicates of a new report.");

        api.MapGet("/cases/{caseId}", async (string caseId, SystemsDatabase db) =>
        {
            using SqliteConnection connection = db.Open();
            CaseRow? row = await connection.QuerySingleOrDefaultAsync<CaseRow>(
                "SELECT id, asset_id, site_id, incident_type, severity, priority, status, summary, opened_on, occurred_on, reported_cost_nok, source_report_id FROM cases WHERE id = @caseId",
                new { caseId });
            if (row is null)
            {
                return Problems.NotFound("Case", caseId);
            }

            var notes = await LoadNotes(connection, [caseId]);
            return Results.Ok(ToDto(row, notes));
        }).WithName("GetCase").WithTags("Cases").WithSummary("One case with its notes.");

        api.MapGet("/procedures", (string? query, int? top) =>
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return Results.Ok(ProceduresHandbook.Sections
                    .Select(s => new ProcedureSearchResult(s.Id, s.Title, 1.0, Excerpt(s.Body)))
                    .ToList());
            }

            var hits = ProcedureSearch.Default.Search(query, Math.Clamp(top ?? 3, 1, 10));
            return Results.Ok(hits.Select(h => new ProcedureSearchResult(h.Section.Id, h.Section.Title, Math.Round(h.Score, 3), Excerpt(h.Section.Body))).ToList());
        }).WithName("SearchProcedures").WithTags("Handbook").WithSummary("Keyword search over the procedures handbook. Returns section ids to read in full.");

        api.MapGet("/procedures/{sectionId}", (string sectionId) =>
        {
            HandbookSection? section = ProceduresHandbook.Sections.FirstOrDefault(s => string.Equals(s.Id, sectionId, StringComparison.OrdinalIgnoreCase));
            return section is null
                ? Problems.NotFound("Procedure", sectionId)
                : Results.Ok(new ProcedureDto(section.Id, section.Title, section.Body, section.Tags, section.PermittedActions.Select(a => a.ToString()).ToList()));
        }).WithName("GetProcedure").WithTags("Handbook").WithSummary("One handbook section in full.");
    }

    internal static async Task<ILookup<string, CaseNoteDto>> LoadNotes(SqliteConnection connection, IEnumerable<string> caseIds)
    {
        var ids = caseIds.ToList();
        if (ids.Count == 0)
        {
            return Enumerable.Empty<CaseNoteRow>().ToLookup(r => r.CaseId, r => new CaseNoteDto(r.Note, r.CreatedOn));
        }

        var rows = await connection.QueryAsync<CaseNoteRow>("SELECT case_id, note, created_on FROM case_notes WHERE case_id IN @ids ORDER BY id", new { ids });
        return rows.ToLookup(r => r.CaseId, r => new CaseNoteDto(r.Note, r.CreatedOn));
    }

    internal static AssetDto ToDto(AssetRow r) => new(r.Id, r.Name, r.Category, r.SiteId, r.SiteName, r.Model, r.SerialNumber, r.SafetyCritical != 0, r.Status);

    internal static PartDto ToDto(PartRow r) => new(r.Id, r.Name, (decimal)r.UnitPriceNok, r.SupplierId, r.SupplierName, r.FitsCategory, (int)r.LeadTimeDays);

    internal static ContactDto ToDto(ContactRow r) => new(r.Id, r.Name, r.Email, r.Phone, r.Role, r.Title, r.SiteId);

    internal static CaseDto ToDto(CaseRow r, ILookup<string, CaseNoteDto> notes) => new(
        r.Id,
        r.AssetId,
        r.SiteId,
        r.IncidentType,
        r.Severity,
        r.Priority,
        r.Status,
        r.Summary,
        r.OpenedOn,
        r.OccurredOn,
        r.ReportedCostNok is double cost ? (decimal)cost : null,
        r.SourceReportId,
        notes[r.Id].ToList());

    private static string Excerpt(string body) => body.Length <= 240 ? body : body[..240].TrimEnd() + "...";
}
