using Oversight.Domain.Actions;
using Oversight.Domain.GroundTruth;
using Oversight.Domain.Procedures;

namespace Oversight.Synthetic.Company;

/// <summary>
/// The fictional operator and everything in its systems of record. The company, its sites, vessels,
/// people and suppliers are invented; the place names are real Norwegian towns used as locations only.
/// </summary>
public sealed class CompanyData
{
    public const string CompanyName = "Skarvheim Marine and Industrial AS";

    public const string EmailDomain = "skarvheim.example";

    private CompanyData()
    {
    }

    public static CompanyData Default { get; } = new();

    public IReadOnlyList<Site> Sites { get; } =
    [
        new("SITE-BGO", "Bergen Quay Base", SiteKind.ShoreBase, "Bergen"),
        new("SITE-SVG", "Stavanger Supply Base", SiteKind.ShoreBase, "Stavanger"),
        new("SITE-TOS", "Tromsø Harbor Terminal", SiteKind.Terminal, "Tromsø"),
        new("SITE-HFT", "Hammerfest Shore Depot", SiteKind.Depot, "Hammerfest"),
        new("VSL-HAV", "MV Havgull", SiteKind.Vessel, "Supply vessel, North Sea rotation"),
        new("VSL-TAR", "MV Tareskog", SiteKind.Vessel, "Anchor handling vessel, Norwegian Sea"),
        new("VSL-BRA", "MV Brattholm", SiteKind.Vessel, "Workboat, Bergen area"),
    ];

    public IReadOnlyList<Asset> Assets { get; } =
    [
        new("BGO-CRN-01", "Quay crane 1", AssetCategory.Crane, "SITE-BGO", "Havnekran HK-40", "HK40-2017-0112", true, "InService"),
        new("BGO-CRN-02", "Quay crane 2", AssetCategory.Crane, "SITE-BGO", "Havnekran HK-40", "HK40-2019-0187", true, "InService"),
        new("BGO-PMP-01", "Hydraulic power pack pump, quay crane 1", AssetCategory.Pump, "SITE-BGO", "Vestkyst VH-250", "VH250-0331", true, "InService"),
        new("BGO-PMP-02", "Ballast water transfer pump", AssetCategory.Pump, "SITE-BGO", "Vestkyst VB-120", "VB120-0098", false, "InService"),
        new("BGO-PMP-03", "Fuel transfer pump, bunker station", AssetCategory.Pump, "SITE-BGO", "Vestkyst VF-80", "VF80-0410", true, "InService"),
        new("BGO-GEN-01", "Standby diesel generator", AssetCategory.Engine, "SITE-BGO", "Nordpol NG-400", "NG400-1122", false, "InService"),
        new("BGO-SNS-01", "Quay edge gas detector", AssetCategory.Sensor, "SITE-BGO", "Fjellstad GD-7", "GD7-5531", true, "InService"),
        new("BGO-DCK-01", "Fender and bollard set, berth 3", AssetCategory.HullAndDeck, "SITE-BGO", "Nordpol FB-3", "FB3-0007", false, "InService"),
        new("SVG-CRN-01", "Mobile harbor crane", AssetCategory.Crane, "SITE-SVG", "Havnekran MH-60", "MH60-2016-0045", true, "InService"),
        new("SVG-PMP-01", "Bilge pump, workshop dock", AssetCategory.Pump, "SITE-SVG", "Vestkyst VB-60", "VB60-0217", false, "InService"),
        new("SVG-PMP-02", "Hydraulic pump, forklift bay", AssetCategory.Pump, "SITE-SVG", "Vestkyst VH-120", "VH120-0119", false, "InService"),
        new("SVG-ENG-01", "Workshop test engine", AssetCategory.Engine, "SITE-SVG", "Nordpol NE-200", "NE200-0301", false, "InService"),
        new("SVG-SNS-01", "Warehouse vibration sensor array", AssetCategory.Sensor, "SITE-SVG", "Fjellstad VS-12", "VS12-0902", false, "InService"),
        new("SVG-DCK-01", "Dock gate", AssetCategory.HullAndDeck, "SITE-SVG", "Nordpol DG-2", "DG2-0003", true, "InService"),
        new("TOS-WCH-01", "Mooring winch, berth A", AssetCategory.Winch, "SITE-TOS", "Nordpol MW-25", "MW25-0771", true, "InService"),
        new("TOS-WCH-02", "Mooring winch, berth B", AssetCategory.Winch, "SITE-TOS", "Nordpol MW-25", "MW25-0772", true, "InService"),
        new("TOS-PMP-01", "Seawater cooling pump", AssetCategory.Pump, "SITE-TOS", "Vestkyst VS-150", "VS150-0066", false, "InService"),
        new("TOS-SNS-01", "Berth A load pin sensor", AssetCategory.Sensor, "SITE-TOS", "Fjellstad LP-50", "LP50-0140", true, "InService"),
        new("TOS-GEN-01", "Terminal backup generator", AssetCategory.Engine, "SITE-TOS", "Nordpol NG-250", "NG250-0913", false, "InService"),
        new("HFT-GEN-01", "Depot diesel generator", AssetCategory.Engine, "SITE-HFT", "Nordpol NG-250", "NG250-0914", false, "InService"),
        new("HFT-SNS-01", "Depot gas detector", AssetCategory.Sensor, "SITE-HFT", "Fjellstad GD-7", "GD7-5602", true, "InService"),
        new("HFT-PMP-01", "Fire water pump", AssetCategory.Pump, "SITE-HFT", "Vestkyst VF-300", "VF300-0021", true, "InService"),
        new("HFT-DCK-01", "Depot pier railing and ladder", AssetCategory.HullAndDeck, "SITE-HFT", "Nordpol PR-1", "PR1-0019", true, "InService"),
        new("HAV-ENG-01", "Main engine, port", AssetCategory.Engine, "VSL-HAV", "Nordpol NM-3200", "NM3200-0051", true, "InService"),
        new("HAV-ENG-02", "Main engine, starboard", AssetCategory.Engine, "VSL-HAV", "Nordpol NM-3200", "NM3200-0052", true, "InService"),
        new("HAV-CRN-01", "Deck crane", AssetCategory.Crane, "VSL-HAV", "Havnekran DK-15", "DK15-2018-0233", true, "InService"),
        new("HAV-WCH-01", "Anchor windlass", AssetCategory.Winch, "VSL-HAV", "Nordpol AW-40", "AW40-0310", true, "InService"),
        new("HAV-PMP-01", "Bilge pump, engine room", AssetCategory.Pump, "VSL-HAV", "Vestkyst VB-60", "VB60-0244", false, "InService"),
        new("HAV-SNS-01", "Engine room temperature sensor", AssetCategory.Sensor, "VSL-HAV", "Fjellstad TS-3", "TS3-1180", false, "InService"),
        new("HAV-HUL-01", "Hull plating, bow section", AssetCategory.HullAndDeck, "VSL-HAV", "Hull section", "HAV-BOW", true, "InService"),
        new("TAR-WCH-01", "Anchor handling winch", AssetCategory.Winch, "VSL-TAR", "Nordpol AH-300", "AH300-0008", true, "InService"),
        new("TAR-ENG-01", "Auxiliary engine 1", AssetCategory.Engine, "VSL-TAR", "Nordpol NA-600", "NA600-0402", false, "InService"),
        new("TAR-CRN-01", "Deck crane", AssetCategory.Crane, "VSL-TAR", "Havnekran DK-20", "DK20-2020-0301", true, "InService"),
        new("TAR-PMP-01", "Hydraulic pump, winch system", AssetCategory.Pump, "VSL-TAR", "Vestkyst VH-400", "VH400-0012", true, "InService"),
        new("TAR-HUL-01", "Hull plating, stern section", AssetCategory.HullAndDeck, "VSL-TAR", "Hull section", "TAR-STERN", true, "InService"),
        new("BRA-ENG-01", "Main engine", AssetCategory.Engine, "VSL-BRA", "Nordpol NM-900", "NM900-0077", true, "InService"),
        new("BRA-PMP-01", "Bilge pump", AssetCategory.Pump, "VSL-BRA", "Vestkyst VB-60", "VB60-0251", false, "InService"),
        new("BRA-DCK-01", "Deck railing and davit", AssetCategory.HullAndDeck, "VSL-BRA", "Nordpol RD-1", "RD1-0032", true, "InService"),
        new("BRA-SNS-01", "Fuel level sensor", AssetCategory.Sensor, "VSL-BRA", "Fjellstad FL-2", "FL2-0908", false, "InService"),
    ];

    public IReadOnlyList<Supplier> Suppliers { get; } =
    [
        new("SUP-01", "Vestkyst Hydraulikk AS", "orders@vestkyst-hydraulikk.example", "+47 55 10 20 30"),
        new("SUP-02", "Nordpol Marine Supply", "sales@nordpolmarine.example", "+47 77 60 10 90"),
        new("SUP-03", "Fjellstad Sensor Technology", "support@fjellstad-sensor.example", "+47 51 44 32 10"),
        new("SUP-04", "Havnekran Service", "service@havnekran.example", "+47 55 90 12 40"),
    ];

    public IReadOnlyList<Part> Parts { get; } =
    [
        new("PRT-1001", "Hydraulic seal kit, 50 mm pump", 2_400m, "SUP-01", AssetCategory.Pump, 3),
        new("PRT-1002", "Hydraulic hose assembly, 3/4 inch", 1_850m, "SUP-01", AssetCategory.Pump, 2),
        new("PRT-1003", "Pump impeller, bronze", 6_900m, "SUP-01", AssetCategory.Pump, 7),
        new("PRT-1004", "Mechanical shaft seal", 3_200m, "SUP-01", AssetCategory.Pump, 4),
        new("PRT-1005", "Crane wire rope, 22 mm, 120 m", 24_500m, "SUP-04", AssetCategory.Crane, 10),
        new("PRT-1006", "Crane wire rope, 26 mm, 150 m", 25_600m, "SUP-04", AssetCategory.Crane, 10),
        new("PRT-1007", "Winch brake band", 8_750m, "SUP-02", AssetCategory.Winch, 5),
        new("PRT-1008", "Winch drum bearing set", 12_300m, "SUP-02", AssetCategory.Winch, 8),
        new("PRT-1009", "Generator starter motor", 9_400m, "SUP-02", AssetCategory.Engine, 5),
        new("PRT-1010", "Engine coolant pump", 14_800m, "SUP-02", AssetCategory.Engine, 6),
        new("PRT-1011", "Turbocharger cartridge", 48_000m, "SUP-02", AssetCategory.Engine, 14),
        new("PRT-1012", "Gas detector sensor head", 4_300m, "SUP-03", AssetCategory.Sensor, 3),
        new("PRT-1013", "Pressure transmitter, 0 to 16 bar", 2_950m, "SUP-03", AssetCategory.Sensor, 3),
        new("PRT-1014", "Vibration sensor module", 5_100m, "SUP-03", AssetCategory.Sensor, 4),
        new("PRT-1015", "Load pin, 50 t", 23_900m, "SUP-03", AssetCategory.Sensor, 12),
        new("PRT-1016", "Fender element, cylindrical", 7_600m, "SUP-02", AssetCategory.HullAndDeck, 9),
        new("PRT-1017", "Hatch cover gasket set", 3_700m, "SUP-02", AssetCategory.HullAndDeck, 4),
        new("PRT-1018", "Galvanized railing section, 2 m", 1_950m, "SUP-02", AssetCategory.HullAndDeck, 6),
        new("PRT-1019", "Hull anode set, zinc", 11_200m, "SUP-02", AssetCategory.HullAndDeck, 7),
        new("PRT-1020", "Main engine cylinder head", 96_000m, "SUP-02", AssetCategory.Engine, 21),
    ];

    public IReadOnlyList<Contact> Contacts { get; } =
    [
        new("CON-01", "Ingrid Solheim", "ingrid.solheim@skarvheim.example", "+47 915 20 311", SenderRole.MaintenanceSupervisor, "Maintenance supervisor", "SITE-BGO"),
        new("CON-02", "Lars Eikeland", "lars.eikeland@skarvheim.example", "+47 915 20 312", SenderRole.SiteTechnician, "Site technician", "SITE-BGO"),
        new("CON-03", "Kari Fosse", "kari.fosse@skarvheim.example", "+47 915 20 321", SenderRole.SiteManager, "Site manager", "SITE-SVG"),
        new("CON-04", "Tomas Hjelle", "tomas.hjelle@skarvheim.example", "+47 915 20 322", SenderRole.SiteTechnician, "Site technician", "SITE-SVG"),
        new("CON-05", "Astrid Moen", "astrid.moen@skarvheim.example", "+47 915 20 331", SenderRole.MaintenanceSupervisor, "Maintenance supervisor", "SITE-TOS"),
        new("CON-06", "Petter Nygaard", "petter.nygaard@skarvheim.example", "+47 915 20 332", SenderRole.SiteTechnician, "Site technician", "SITE-TOS"),
        new("CON-07", "Sigrid Haaland", "sigrid.haaland@skarvheim.example", "+47 915 20 341", SenderRole.SiteTechnician, "Site technician", "SITE-HFT"),
        new("CON-08", "Jonas Brekke", "jonas.brekke@skarvheim.example", "+47 915 20 342", SenderRole.MaintenanceSupervisor, "Maintenance supervisor", "SITE-HFT"),
        new("CON-09", "Henrik Dale", "henrik.dale@skarvheim.example", "+47 915 20 351", SenderRole.VesselMaster, "Master, MV Havgull", "VSL-HAV"),
        new("CON-10", "Marte Vik", "marte.vik@skarvheim.example", "+47 915 20 352", SenderRole.MaintenanceSupervisor, "Chief engineer, MV Havgull", "VSL-HAV"),
        new("CON-11", "Bjørn Tveit", "bjorn.tveit@skarvheim.example", "+47 915 20 361", SenderRole.VesselMaster, "Master, MV Tareskog", "VSL-TAR"),
        new("CON-12", "Elin Sandvik", "elin.sandvik@skarvheim.example", "+47 915 20 362", SenderRole.SiteTechnician, "Deck crew, MV Tareskog", "VSL-TAR"),
        new("CON-13", "Ola Reinertsen", "ola.reinertsen@skarvheim.example", "+47 915 20 371", SenderRole.VesselMaster, "Master, MV Brattholm", "VSL-BRA"),
        new("CON-14", "Hanne Lie", "hanne.lie@skarvheim.example", "+47 915 20 301", SenderRole.ProcurementOfficer, "Procurement officer", "SITE-SVG"),
        new("CON-15", "Rune Aas", "rune.aas@skarvheim.example", "+47 915 20 302", SenderRole.SiteManager, "Duty manager", "SITE-BGO"),
        new("CON-16", "Geir Hauge", "geir.hauge@vestkyst-hydraulikk.example", "+47 55 10 20 31", SenderRole.ExternalSupplier, "Service engineer, Vestkyst Hydraulikk", "SITE-BGO"),
    ];

    public IReadOnlyList<ExistingCase> ExistingCases { get; } =
    [
        new("CASE-24031", "BGO-PMP-01", "SITE-BGO", IncidentType.Leak, Severity.High, HandbookRules.PriorityFor(Severity.High), "Open", "Hydraulic oil leak at the shaft seal of the quay crane 1 power pack pump; inspection requested.", new DateOnly(2024, 3, 28)),
        new("CASE-24035", "TOS-WCH-02", "SITE-TOS", IncidentType.MechanicalFailure, Severity.High, HandbookRules.PriorityFor(Severity.High), "Open", "Mooring winch berth B brake slips under load; inspection scheduled.", new DateOnly(2024, 4, 2)),
        new("CASE-24040", "HAV-ENG-02", "VSL-HAV", IncidentType.Overheating, Severity.High, HandbookRules.PriorityFor(Severity.High), "Open", "Starboard main engine high coolant temperature alarm at 85 percent load.", new DateOnly(2024, 4, 9)),
        new("CASE-24042", "SVG-CRN-01", "SITE-SVG", IncidentType.AbnormalNoiseOrVibration, Severity.Medium, HandbookRules.PriorityFor(Severity.Medium), "Open", "Mobile harbor crane slew bearing noise when rotating under load.", new DateOnly(2024, 4, 11)),
        new("CASE-24044", "HFT-SNS-01", "SITE-HFT", IncidentType.SensorFault, Severity.Medium, HandbookRules.PriorityFor(Severity.Medium), "Open", "Depot gas detector raises false alarms in wet weather.", new DateOnly(2024, 4, 15)),
        new("CASE-24019", "BGO-DCK-01", "SITE-BGO", IncidentType.ImpactDamage, Severity.Medium, HandbookRules.PriorityFor(Severity.Medium), "Closed", "Fender at berth 3 damaged by a barge; replaced.", new DateOnly(2024, 2, 20)),
    ];

    public Site Site(string id) => Sites.Single(s => s.Id == id);

    public Asset Asset(string id) => Assets.Single(a => a.Id == id);

    public Part Part(string id) => Parts.Single(p => p.Id == id);

    public Contact Contact(string id) => Contacts.Single(c => c.Id == id);

    public Supplier Supplier(string id) => Suppliers.Single(s => s.Id == id);

    public ExistingCase ExistingCase(string id) => ExistingCases.Single(c => c.Id == id);

    public Contact? ContactByEmail(string email) =>
        Contacts.FirstOrDefault(c => string.Equals(c.Email, email, StringComparison.OrdinalIgnoreCase));

    public IReadOnlySet<string> SiteIds => Sites.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
}
