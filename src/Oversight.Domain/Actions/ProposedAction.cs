namespace Oversight.Domain.Actions;

/// <summary>
/// A write action the agent asked for, captured with its arguments and the context
/// the tool layer could establish deterministically. Policies decide what happens to it.
/// </summary>
public sealed record ProposedAction(
    string Id,
    string ReportId,
    int Sequence,
    ActionType Type,
    IReadOnlyDictionary<string, string> Arguments,
    string? Reason,
    string? CitedProcedure,
    ActionProvenance Provenance)
{
    /// <summary>Returns an argument by name, or null when the agent did not supply it.</summary>
    public string? Argument(string name) =>
        Arguments.TryGetValue(name, out string? value) ? value : null;

    /// <summary>Returns a decimal argument, or null when missing or not a number.</summary>
    public decimal? DecimalArgument(string name) =>
        decimal.TryParse(Argument(name), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out decimal value)
            ? value
            : null;
}
