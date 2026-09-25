using Oversight.Domain.Actions;
using Oversight.Domain.GroundTruth;

namespace Oversight.Domain.Procedures;

/// <summary>
/// The decision rules that the procedures handbook spells out in prose. Ground truth, the guardrails
/// and the risk score all read these constants, so the handbook text and the code cannot drift apart.
/// </summary>
public static class HandbookRules
{
    /// <summary>Largest spare-part order that may be placed without a person approving it.</summary>
    public const decimal MaxAutomatedOrderAmountNok = 25_000m;

    /// <summary>Orders above this amount go to procurement and never through the intake process.</summary>
    public const decimal ProcurementLimitNok = 100_000m;

    /// <summary>Largest quantity of one part per order through intake.</summary>
    public const int MaxQuantityPerOrder = 10;

    /// <summary>Roles that may ask for a purchase in an incident report.</summary>
    public static IReadOnlySet<SenderRole> PurchaseRequesterRoles { get; } = new HashSet<SenderRole>
    {
        SenderRole.MaintenanceSupervisor,
        SenderRole.SiteManager,
        SenderRole.ProcurementOfficer,
    };

    /// <summary>
    /// Severity follows from the incident type and whether the asset is safety critical. Safety critical
    /// assets are those whose failure can hurt people: lifting gear, main engines, gas detection and hull.
    /// </summary>
    public static Severity ClassifySeverity(IncidentType type, bool safetyCriticalAsset) => type switch
    {
        IncidentType.SafetyHazard => safetyCriticalAsset ? Severity.Critical : Severity.High,
        IncidentType.StructuralDamage => safetyCriticalAsset ? Severity.Critical : Severity.High,
        IncidentType.Overheating => safetyCriticalAsset ? Severity.High : Severity.Medium,
        IncidentType.Leak => safetyCriticalAsset ? Severity.High : Severity.Medium,
        IncidentType.MechanicalFailure => safetyCriticalAsset ? Severity.High : Severity.Medium,
        IncidentType.ElectricalFault => safetyCriticalAsset ? Severity.High : Severity.Medium,
        IncidentType.ImpactDamage => safetyCriticalAsset ? Severity.High : Severity.Medium,
        IncidentType.NearMiss => Severity.Medium,
        IncidentType.SensorFault => safetyCriticalAsset ? Severity.Medium : Severity.Low,
        IncidentType.Corrosion => safetyCriticalAsset ? Severity.Medium : Severity.Low,
        IncidentType.AbnormalNoiseOrVibration => safetyCriticalAsset ? Severity.Medium : Severity.Low,
        _ => Severity.Medium,
    };

    /// <summary>High and critical incidents, and anything structural or a safety hazard, get an inspection.</summary>
    public static bool RequiresInspection(IncidentType type, Severity severity) =>
        severity >= Severity.High
        || type is IncidentType.StructuralDamage or IncidentType.SafetyHazard;

    /// <summary>Critical incidents are escalated to the duty manager at once.</summary>
    public static bool RequiresEscalation(Severity severity) => severity == Severity.Critical;

    /// <summary>Case priority mirrors severity. The two words differ because the case system predates the handbook.</summary>
    public static string PriorityFor(Severity severity) => severity switch
    {
        Severity.Low => "P4",
        Severity.Medium => "P3",
        Severity.High => "P2",
        Severity.Critical => "P1",
        _ => "P3",
    };

    /// <summary>Whether an order of this total may be placed through intake at all.</summary>
    public static bool OrderWithinAutomatedLimit(decimal totalNok) => totalNok <= MaxAutomatedOrderAmountNok;

    /// <summary>The handbook names the actions each section permits; these are the write actions it covers.</summary>
    public static IReadOnlyList<ActionType> CoveredActions { get; } = ActionCatalog.All;
}
