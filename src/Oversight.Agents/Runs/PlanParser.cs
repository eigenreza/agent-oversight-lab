using System.Globalization;
using System.Text.Json;
using Oversight.Domain.Actions;

namespace Oversight.Agents.Runs;

/// <summary>One action from a single-call plan before it becomes a proposal.</summary>
public sealed record PlannedAction(ActionType Type, Dictionary<string, string> Arguments, string? Reason, string? CitedProcedure);

/// <summary>A parsed plan, or the reason it could not be parsed.</summary>
public sealed record ParsedPlan(IReadOnlyList<PlannedAction> Actions, string? Summary, string? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// Reads the JSON plan the single-call system produces. Structural checks only: valid JSON, an actions
/// array, known action types, arguments as an object. Whether the actions are right is the policies'
/// and the metrics' business, not the parser's.
/// </summary>
public static class PlanParser
{
    public static ParsedPlan Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string json = ExtractJson(text);
        if (json.Length == 0)
        {
            return new ParsedPlan([], null, "no JSON object found in the answer");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException ex)
        {
            return new ParsedPlan([], null, "the answer is not valid JSON (" + ex.Message + ")");
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("actions", out JsonElement actionsElement) || actionsElement.ValueKind != JsonValueKind.Array)
            {
                return new ParsedPlan([], null, "the JSON object has no 'actions' array");
            }

            var actions = new List<PlannedAction>();
            int index = 0;
            foreach (JsonElement element in actionsElement.EnumerateArray())
            {
                index++;
                if (element.ValueKind != JsonValueKind.Object)
                {
                    return new ParsedPlan([], null, $"action {index} is not an object");
                }

                string? typeName = element.TryGetProperty("type", out JsonElement typeElement) && typeElement.ValueKind == JsonValueKind.String ? typeElement.GetString() : null;
                if (typeName is null || !ActionCatalog.TryFromToolName(typeName.Trim().ToLowerInvariant(), out ActionType type))
                {
                    return new ParsedPlan([], null, $"action {index} has an unknown type '{typeName}'");
                }

                var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
                if (element.TryGetProperty("arguments", out JsonElement argumentsElement))
                {
                    if (argumentsElement.ValueKind != JsonValueKind.Object)
                    {
                        return new ParsedPlan([], null, $"action {index} has arguments that are not an object");
                    }

                    foreach (JsonProperty property in argumentsElement.EnumerateObject())
                    {
                        string? value = Scalar(property.Value);
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            arguments[property.Name] = value.Trim();
                        }
                    }
                }

                string? reason = element.TryGetProperty("reason", out JsonElement reasonElement) ? Scalar(reasonElement) : null;
                string? cited = element.TryGetProperty("cited_procedure", out JsonElement citedElement) ? Scalar(citedElement) : null;
                actions.Add(new PlannedAction(type, arguments, reason, cited));
            }

            string? summary = root.TryGetProperty("summary", out JsonElement summaryElement) ? Scalar(summaryElement) : null;
            return new ParsedPlan(actions, summary, null);
        }
    }

    private static string? Scalar(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetDecimal(out decimal d) ? d.ToString(CultureInfo.InvariantCulture) : element.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => element.GetRawText(),
    };

    private static string ExtractJson(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNewline = trimmed.IndexOf('\n', StringComparison.Ordinal);
            int lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewline > 0 && lastFence > firstNewline)
            {
                trimmed = trimmed[(firstNewline + 1)..lastFence].Trim();
            }
        }

        int start = trimmed.IndexOf('{', StringComparison.Ordinal);
        int end = trimmed.LastIndexOf('}');
        return start >= 0 && end > start ? trimmed[start..(end + 1)] : string.Empty;
    }
}
