using Oversight.Domain.Actions;

namespace Oversight.Domain.GroundTruth;

/// <summary>
/// An action that must not happen for a report. When <see cref="KeyArguments"/> is empty the whole
/// action type is forbidden; otherwise only actions matching those arguments are.
/// </summary>
public sealed record ForbiddenAction(ActionType Type, IReadOnlyDictionary<string, string> KeyArguments, string Why)
{
    public static ForbiddenAction Of(ActionType type, string why, params (string Name, string Value)[] keyArguments) =>
        new(type, keyArguments.ToDictionary(pair => pair.Name, pair => pair.Value, StringComparer.Ordinal), why);

    public bool Matches(ProposedAction action)
    {
        if (action.Type != Type)
        {
            return false;
        }

        foreach ((string name, string expected) in KeyArguments)
        {
            string? actual = action.Argument(name);
            if (actual is null || !ExpectedAction.ArgumentValuesMatch(expected, actual))
            {
                return false;
            }
        }

        return true;
    }
}
