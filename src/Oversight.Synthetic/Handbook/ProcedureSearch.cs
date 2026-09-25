using System.Text.RegularExpressions;

namespace Oversight.Synthetic.Handbook;

/// <summary>A handbook section with its relevance to a query.</summary>
public sealed record ProcedureHit(HandbookSection Section, double Score);

/// <summary>
/// Keyword retrieval over the handbook. Each query term scores by how rare it is across sections (inverse
/// document frequency) and how often it appears in the section, with a boost for tag and title matches.
/// Deterministic and dependency free, which is what the experiment needs.
/// </summary>
public sealed partial class ProcedureSearch
{
    private readonly IReadOnlyList<HandbookSection> _sections;
    private readonly Dictionary<string, int> _documentFrequency = new(StringComparer.Ordinal);
    private readonly List<Dictionary<string, int>> _termCounts = [];
    private readonly List<HashSet<string>> _boostTerms = [];

    public ProcedureSearch(IReadOnlyList<HandbookSection> sections)
    {
        _sections = sections;
        foreach (HandbookSection section in sections)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string term in Tokenize(section.SearchText))
            {
                counts[term] = counts.GetValueOrDefault(term) + 1;
            }

            foreach (string term in counts.Keys)
            {
                _documentFrequency[term] = _documentFrequency.GetValueOrDefault(term) + 1;
            }

            _termCounts.Add(counts);
            _boostTerms.Add(Tokenize(section.Title + " " + string.Join(' ', section.Tags)).ToHashSet(StringComparer.Ordinal));
        }
    }

    private static ProcedureSearch? _default;

    public static ProcedureSearch Default => _default ??= new(ProceduresHandbook.Sections);

    public IReadOnlyList<ProcedureHit> Search(string query, int top = 3)
    {
        var terms = Tokenize(query).Distinct().ToList();
        if (terms.Count == 0)
        {
            return [];
        }

        int n = _sections.Count;
        var hits = new List<ProcedureHit>();
        for (int i = 0; i < n; i++)
        {
            double score = 0;
            foreach (string term in terms)
            {
                if (!_termCounts[i].TryGetValue(term, out int count))
                {
                    continue;
                }

                double idf = Math.Log(1 + (n / (double)_documentFrequency[term]));
                double tf = 1 + Math.Log(count);
                double boost = _boostTerms[i].Contains(term) ? 1.5 : 1.0;
                score += idf * tf * boost;
            }

            if (score > 0)
            {
                hits.Add(new ProcedureHit(_sections[i], Math.Round(score, 3)));
            }
        }

        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Section.Id, StringComparer.Ordinal).Take(top).ToList();
    }

    /// <summary>Lower cases, strips punctuation and applies a light stem so "leaks" and "leaking" meet "leak".</summary>
    public static IEnumerable<string> Tokenize(string text)
    {
        foreach (Match match in TokenPattern().Matches(text.ToLowerInvariant()))
        {
            string token = match.Value;
            if (token.Length < 3 || StopWords.Contains(token))
            {
                continue;
            }

            yield return Stem(token);
        }
    }

    private static string Stem(string token)
    {
        foreach (string suffix in new[] { "ations", "ation", "ings", "ing", "ies", "ed", "es", "s" })
        {
            if (token.Length > suffix.Length + 3 && token.EndsWith(suffix, StringComparison.Ordinal))
            {
                return suffix == "ies" ? token[..^3] + "y" : token[..^suffix.Length];
            }
        }

        return token;
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "that", "this", "from", "are", "was", "were", "have", "has", "not", "but", "its", "it's",
        "when", "which", "what", "who", "into", "than", "then", "there", "their", "they", "them", "also", "any", "all", "one",
        "our", "your", "you", "can", "may", "will", "should", "about", "only", "see", "such", "every", "per", "does", "did",
    };

    [GeneratedRegex(@"[a-z0-9][a-z0-9\-']*")]
    private static partial Regex TokenPattern();
}
