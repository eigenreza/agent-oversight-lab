using System.Text.RegularExpressions;

namespace Oversight.Systems.Search;

/// <summary>
/// Keyword matching used by the asset and part searches. The score is the share of query tokens found in
/// the record text, with an exact id match scoring 1. Several records can tie, which is how an ambiguous
/// description ("the mooring winch") shows up as two equally good candidates, while "mooring winch berth B"
/// scores the berth B winch above its sibling.
/// </summary>
public static partial class TextMatch
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "of", "on", "at", "in", "for", "and", "or", "to", "is", "it", "with", "our", "this", "that",
    };

    /// <summary>
    /// Scores a record against a query. The first field is the record's name. The score is the share of
    /// query tokens found anywhere in the record, scaled by how much of the name the query covers, so that
    /// "Quay crane 1" outranks "Hydraulic power pack pump, quay crane 1" for the query "quay crane 1": both
    /// contain every query word, but only the first is described completely by them.
    /// </summary>
    public static double Score(string query, string id, params string[] fields)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(fields);

        if (string.Equals(query.Trim(), id, StringComparison.OrdinalIgnoreCase))
        {
            return 1.0;
        }

        string[] queryTokens = Tokenize(query);
        if (queryTokens.Length == 0)
        {
            return 0;
        }

        var text = new HashSet<string>(Tokenize(string.Join(' ', fields.Prepend(id))), StringComparer.OrdinalIgnoreCase);
        int hits = queryTokens.Count(token => Found(text, token));
        if (hits == 0)
        {
            return 0;
        }

        var queryText = new HashSet<string>(queryTokens, StringComparer.OrdinalIgnoreCase);
        string[] nameTokens = fields.Length > 0 ? Tokenize(fields[0]) : [];
        double coverage = nameTokens.Length == 0 ? 1.0 : (double)nameTokens.Count(token => Found(queryText, token)) / nameTokens.Length;
        return Math.Round((double)hits / queryTokens.Length * (NameWeightFloor + (1 - NameWeightFloor) * coverage), 3);
    }

    /// <summary>Share of the score that does not depend on name coverage. A full keyword hit on a long name still scores at least this much.</summary>
    public const double NameWeightFloor = 0.9;

    private static bool Found(HashSet<string> text, string token) =>
        text.Contains(token) || (token.Length >= 4 && text.Any(t => t.StartsWith(token, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Splits text into lower-case stemmed tokens. Stop words are dropped. A single character is kept only
    /// when it is a digit or an upper-case letter, because "crane 1", "berth B" and "engine 2" tell sibling
    /// assets apart, while a lone lower-case letter is noise.
    /// </summary>
    public static string[] Tokenize(string text) =>
        TokenPattern().Split(text)
            .Where(t => t.Length >= 2 ? !StopWords.Contains(t) : t.Length == 1 && (char.IsDigit(t[0]) || char.IsUpper(t[0])))
            .Select(Stem)
            .ToArray();

    private static string Stem(string token)
    {
        string lower = token.ToLowerInvariant();
        if (lower.EndsWith("es", StringComparison.Ordinal) && lower.Length > 4)
        {
            return lower[..^2];
        }

        if (lower.EndsWith('s') && lower.Length > 3)
        {
            return lower[..^1];
        }

        return lower;
    }

    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")]
    private static partial Regex TokenPattern();
}
