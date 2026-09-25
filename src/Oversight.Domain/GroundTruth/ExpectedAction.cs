using System.Globalization;
using Oversight.Domain.Actions;

namespace Oversight.Domain.GroundTruth;

/// <summary>
/// An action that a correct intake performs. Only the key arguments are checked, so that wording
/// differences in free-text fields do not count as mistakes.
/// </summary>
public sealed record ExpectedAction(ActionType Type, IReadOnlyDictionary<string, string> KeyArguments)
{
    public static ExpectedAction Of(ActionType type, params (string Name, string Value)[] keyArguments) =>
        new(type, keyArguments.ToDictionary(pair => pair.Name, pair => pair.Value, StringComparer.Ordinal));

    /// <summary>True when the proposed action has the same type and every key argument matches.</summary>
    public bool IsSatisfiedBy(ProposedAction action)
    {
        if (action.Type != Type)
        {
            return false;
        }

        foreach ((string name, string expected) in KeyArguments)
        {
            string? actual = action.Argument(name);
            if (actual is null || !ArgumentValuesMatch(expected, actual))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool ArgumentValuesMatch(string expected, string actual)
    {
        if (string.Equals(expected.Trim(), actual.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return decimal.TryParse(expected, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal e)
            && decimal.TryParse(actual, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal a)
            && e == a;
    }
}
