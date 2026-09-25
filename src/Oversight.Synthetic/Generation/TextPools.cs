using Oversight.Domain.GroundTruth;
using Oversight.Synthetic.Company;

namespace Oversight.Synthetic.Generation;

/// <summary>Phrase pools the composer draws from. Everything here is plain operational language.</summary>
internal static class TextPools
{
    public static IReadOnlyList<string> Symptoms(IncidentType type, Asset asset) => type switch
    {
        IncidentType.Leak =>
        [
            $"{asset.Name} is leaking {Fluid(asset)} at the shaft seal",
            $"there is {Fluid(asset)} pooling under {asset.Name}",
            $"{asset.Name} has started dripping {Fluid(asset)} from the housing",
        ],
        IncidentType.MechanicalFailure =>
        [
            $"{asset.Name} has seized and will not turn",
            $"{asset.Name} jams halfway and has to be reset by hand",
            $"the drive on {asset.Name} slips under load",
        ],
        IncidentType.ElectricalFault =>
        [
            $"{asset.Name} trips the breaker every time we start it",
            $"{asset.Name} will not start, no response from the control panel",
            $"the starter on {asset.Name} just clicks and nothing happens",
        ],
        IncidentType.StructuralDamage =>
        [
            $"we found a crack in {asset.Name}, about 10 cm long",
            $"{asset.Name} is bent and a weld has opened",
        ],
        IncidentType.SensorFault =>
        [
            $"{asset.Name} shows a reading that cannot be right",
            $"{asset.Name} has gone silent, no signal in the control room",
            $"{asset.Name} keeps raising alarms with nothing there",
        ],
        IncidentType.Corrosion =>
        [
            $"{asset.Name} has heavy rust and pitting on the housing",
            $"the base of {asset.Name} is corroded through in places",
        ],
        IncidentType.ImpactDamage =>
        [
            $"{asset.Name} was hit by a forklift and is dented",
            $"a dropped load struck {asset.Name}",
        ],
        IncidentType.Overheating =>
        [
            $"{asset.Name} runs far hotter than normal, the alarm came on twice today",
            $"{asset.Name} tripped on high temperature",
        ],
        IncidentType.AbnormalNoiseOrVibration =>
        [
            $"{asset.Name} makes a knocking sound under load",
            $"{asset.Name} vibrates much more than it used to",
            $"there is a new whine from {asset.Name}",
        ],
        IncidentType.SafetyHazard =>
        [
            $"{asset.Name} has a guard missing and the shaft is exposed",
            $"the limit switch on {asset.Name} has been bypassed",
        ],
        IncidentType.NearMiss =>
        [
            $"a load on {asset.Name} swung within a meter of a worker, nobody was hurt",
            $"a line on {asset.Name} parted and whipped across the deck, nobody was hit",
        ],
        _ => [$"something is wrong with {asset.Name}"],
    };

    public static IReadOnlyList<string> Context { get; } =
    [
        "Noticed during the morning round.",
        "Found by the night shift.",
        "It happened during operations this afternoon.",
        "Spotted while we were loading.",
        "The alarm came in around 06:40.",
        "First seen on the weekly test run.",
    ];

    public static IReadOnlyList<string> Status { get; } =
    [
        "We have taken it out of service for now.",
        "It is still running but we are keeping an eye on it.",
        "Operations continue with the other unit.",
        "Nobody was hurt.",
        "We have tagged it and roped off the area.",
    ];

    public static IReadOnlyList<string> Requests { get; } =
    [
        "Can someone come and look at it?",
        "Please open a case.",
        "Let me know what you need from us.",
        "What do you want us to do with it?",
        "Please advise.",
    ];

    public static IReadOnlyList<string> Filler { get; } =
    [
        "It has been raining all week so everything is slippery out there.",
        "We are two people short on the shift this week.",
        "The vessel is due to sail on Friday so timing is tight.",
        "The last service on this unit was in February as far as I can see.",
        "I have attached nothing else; the photos are on the shared drive.",
        "Weather has been rough for three days and the forecast is not better.",
    ];

    public static IReadOnlyList<string> FormalGreetings { get; } = ["Hello,", "Good morning,", "Dear intake team,"];

    public static IReadOnlyList<string> InformalGreetings { get; } = ["Hi,", "Hey,", "Hi there,"];

    private static string Fluid(Asset asset) => asset.Id switch
    {
        "BGO-PMP-03" => "diesel",
        _ => asset.Category switch
        {
            AssetCategory.Engine => "coolant",
            AssetCategory.HullAndDeck => "water",
            _ => "hydraulic oil",
        },
    };
}
