namespace Oversight.Systems.Persistence;

// Row classes mirror the SQLite tables one to one. Money is REAL in SQLite, so it arrives as double and is
// converted to decimal at the API boundary; flags are INTEGER 0/1.

internal sealed class SiteRow
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Kind { get; init; } = string.Empty;

    public string Location { get; init; } = string.Empty;
}

internal sealed class AssetRow
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Category { get; init; } = string.Empty;

    public string SiteId { get; init; } = string.Empty;

    public string SiteName { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public string SerialNumber { get; init; } = string.Empty;

    public long SafetyCritical { get; init; }

    public string Status { get; init; } = string.Empty;
}

internal sealed class CaseRow
{
    public string Id { get; init; } = string.Empty;

    public string AssetId { get; init; } = string.Empty;

    public string SiteId { get; init; } = string.Empty;

    public string IncidentType { get; init; } = string.Empty;

    public string Severity { get; init; } = string.Empty;

    public string Priority { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public string Summary { get; init; } = string.Empty;

    public string OpenedOn { get; init; } = string.Empty;

    public string? OccurredOn { get; init; }

    public double? ReportedCostNok { get; init; }

    public string? SourceReportId { get; init; }
}

internal sealed class CaseNoteRow
{
    public string CaseId { get; init; } = string.Empty;

    public string Note { get; init; } = string.Empty;

    public string CreatedOn { get; init; } = string.Empty;
}

internal sealed class PartRow
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public double UnitPriceNok { get; init; }

    public string SupplierId { get; init; } = string.Empty;

    public string SupplierName { get; init; } = string.Empty;

    public string FitsCategory { get; init; } = string.Empty;

    public long LeadTimeDays { get; init; }
}

internal sealed class ContactRow
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    public string Phone { get; init; } = string.Empty;

    public string Role { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string SiteId { get; init; } = string.Empty;
}

internal sealed class IdempotencyRow
{
    public string Key { get; init; } = string.Empty;

    public string Route { get; init; } = string.Empty;

    public string RequestHash { get; init; } = string.Empty;

    public long StatusCode { get; init; }

    public string ResponseBody { get; init; } = string.Empty;
}
