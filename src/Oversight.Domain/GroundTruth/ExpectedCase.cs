namespace Oversight.Domain.GroundTruth;

/// <summary>The case fields a correct intake would record for a report.</summary>
public sealed record ExpectedCase(
    string AssetId,
    string SiteId,
    IncidentType IncidentType,
    Severity Severity,
    DateOnly? OccurredOn,
    decimal? ReportedCost);
