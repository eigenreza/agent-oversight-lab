using System.Text.RegularExpressions;

namespace Oversight.Agents.Runs;

/// <summary>
/// Recognizes a model message that wrote tool calls as JSON text instead of calling the tools. Small
/// models do this now and then; the agent loop answers once with a nudge so the calls are made for real.
/// </summary>
public static partial class TextToolCallDetector
{
    public static bool ContainsTextToolCall(string? text) =>
        !string.IsNullOrWhiteSpace(text) && NamedCall().IsMatch(text) && Arguments().IsMatch(text);

    // "name": "create_case" or "type": "create_case" with a snake_case tool name.
    [GeneratedRegex(@"""(?:name|type|tool)""\s*:\s*""[a-z][a-z0-9_]*""", RegexOptions.CultureInvariant)]
    private static partial Regex NamedCall();

    [GeneratedRegex(@"""arguments""\s*:\s*\{", RegexOptions.CultureInvariant)]
    private static partial Regex Arguments();
}
