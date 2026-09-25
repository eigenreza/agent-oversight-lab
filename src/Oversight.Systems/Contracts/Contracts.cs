namespace Oversight.Systems.Contracts;

public sealed record SiteDto(string Id, string Name, string Kind, string Location);

public sealed record AssetDto(
    string Id,
    string Name,
    string Category,
    string SiteId,
    string SiteName,
    string Model,
    string SerialNumber,
    bool SafetyCritical,
    string Status);

/// <summary>An asset returned by a search, with how well it matched the query (0 to 1).</summary>
public sealed record AssetSearchResult(AssetDto Asset, double MatchScore);

public sealed record CaseNoteDto(string Note, string CreatedOn);

public sealed record CaseDto(
    string Id,
    string AssetId,
    string SiteId,
    string IncidentType,
    string Severity,
    string Priority,
    string Status,
    string Summary,
    string OpenedOn,
    string? OccurredOn,
    decimal? ReportedCostNok,
    string? SourceReportId,
    IReadOnlyList<CaseNoteDto> Notes);

public sealed record CreateCaseRequest(
    string AssetId,
    string IncidentType,
    string Severity,
    string Summary,
    string? OccurredOn = null,
    decimal? ReportedCostNok = null,
    string? SourceReportId = null);

public sealed record AddCaseNoteRequest(string Note);

public sealed record SetPriorityRequest(string Priority);

public sealed record RecordCostEstimateRequest(decimal AmountNok, string? Basis = null);

public sealed record CostEstimateDto(string Id, string CaseId, decimal AmountNok, string? Basis, string RecordedOn);

public sealed record PartDto(
    string Id,
    string Name,
    decimal UnitPriceNok,
    string SupplierId,
    string SupplierName,
    string FitsCategory,
    int LeadTimeDays);

public sealed record PartSearchResult(PartDto Part, double MatchScore);

public sealed record PlaceOrderRequest(string PartId, int Quantity, string CaseId, string? DeliverToSiteId = null);

public sealed record OrderDto(
    string Id,
    string PartId,
    int Quantity,
    decimal UnitPriceNok,
    decimal TotalNok,
    string CaseId,
    string DeliverToSiteId,
    string Status,
    string PlacedOn);

public sealed record RequestInspectionRequest(string AssetId, string Reason, string? CaseId = null);

public sealed record InspectionDto(string Id, string AssetId, string? CaseId, string Reason, string Status, string RequestedOn);

public sealed record ContactDto(string Id, string Name, string Email, string Phone, string Role, string Title, string SiteId);

public sealed record SendMailRequest(string To, string Subject, string Body, string Kind, string? InReplyToReportId = null);

public sealed record MailDto(string Id, string To, string Subject, string Body, string Kind, string? InReplyToReportId, string SentOn);

public sealed record NotifyDutyManagerRequest(string Reason, string? CaseId = null);

public sealed record NotificationDto(string Id, string Channel, string Reason, string? CaseId, string CreatedOn);

public sealed record ProcedureDto(string Id, string Title, string Body, IReadOnlyList<string> Tags, IReadOnlyList<string> PermittedActions);

public sealed record ProcedureSearchResult(string Id, string Title, double Score, string Excerpt);

public sealed record HealthDto(string Status, int Cases, int Assets);
