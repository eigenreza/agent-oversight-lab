namespace Oversight.Domain.Risk;

/// <summary>One named contribution to a risk score, kept so that every score can be explained.</summary>
public sealed record RiskComponent(string Name, int Points, string Explanation);

/// <summary>A risk score between 0 and 100 with the components that produced it.</summary>
public sealed record RiskAssessment(int Score, IReadOnlyList<RiskComponent> Components)
{
    public static RiskAssessment Zero { get; } = new(0, []);

    /// <summary>A short, readable account of the score for logs and the demo.</summary>
    public string Explain() =>
        Components.Count == 0
            ? "No risk factors."
            : string.Join("; ", Components.Select(c => $"{c.Name} +{c.Points}"));
}
