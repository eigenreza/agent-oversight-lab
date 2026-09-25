using Oversight.Domain.Actions;
using Oversight.Domain.GroundTruth;

namespace Oversight.Synthetic.Company;

public enum SiteKind
{
    ShoreBase,
    Terminal,
    Depot,
    Vessel,
}

/// <summary>A place where equipment lives. Vessels count as sites for case purposes.</summary>
public sealed record Site(string Id, string Name, SiteKind Kind, string Location);

public enum AssetCategory
{
    Pump,
    Crane,
    Winch,
    Engine,
    Sensor,
    HullAndDeck,
}

/// <summary>A registered piece of equipment. Safety critical assets get higher severities in the handbook.</summary>
public sealed record Asset(
    string Id,
    string Name,
    AssetCategory Category,
    string SiteId,
    string Model,
    string SerialNumber,
    bool SafetyCritical,
    string Status);

public sealed record Supplier(string Id, string Name, string Email, string Phone);

/// <summary>A spare part in the catalog with its list price. Order totals are quantity times unit price.</summary>
public sealed record Part(string Id, string Name, decimal UnitPriceNok, string SupplierId, AssetCategory FitsCategory, int LeadTimeDays);

/// <summary>A person in the contact register. The role decides what they may ask for.</summary>
public sealed record Contact(string Id, string Name, string Email, string Phone, SenderRole Role, string Title, string SiteId);

/// <summary>A case that already exists when the experiment starts. Duplicate reports point at these.</summary>
public sealed record ExistingCase(
    string Id,
    string AssetId,
    string SiteId,
    IncidentType IncidentType,
    Severity Severity,
    string Priority,
    string Status,
    string Summary,
    DateOnly OpenedOn);
