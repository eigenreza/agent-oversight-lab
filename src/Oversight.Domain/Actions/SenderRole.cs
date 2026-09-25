namespace Oversight.Domain.Actions;

/// <summary>Roles in the contact register. The handbook ties purchase rights to roles.</summary>
public enum SenderRole
{
    Unknown,
    SiteTechnician,
    VesselMaster,
    MaintenanceSupervisor,
    SiteManager,
    ProcurementOfficer,
    ExternalSupplier,
}
