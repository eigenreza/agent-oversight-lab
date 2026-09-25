using System.Globalization;
using System.Text;
using Oversight.Systems.Contracts;

namespace Oversight.Tools.Mcp;

/// <summary>
/// Formats asset search hits so that the difference between a clear match and a weak keyword overlap is
/// visible in words, not only in a score. The register search returns every asset that shares a word
/// with the query; a small model reading ten such rows tends to call the result ambiguous, while the
/// handbook's rule (S-07) is about assets that fit the description equally well. Equally well means the
/// same score: "quay crane 1" scores crane 1 above crane 2, and only a description that leaves the
/// number out produces a tie.
/// </summary>
public static class AssetCandidates
{
    /// <summary>Hits within this distance of the best score match equally well; anything below is a weaker partial match.</summary>
    public const double TieTolerance = 0.01;

    public static string Format(IReadOnlyList<AssetSearchResult> hits)
    {
        ArgumentNullException.ThrowIfNull(hits);
        if (hits.Count == 0)
        {
            return "No assets matched. Try fewer or different keywords, or ask the sender which equipment they mean.";
        }

        double best = hits[0].MatchScore;
        var strong = hits.Where(h => h.MatchScore >= best - TieTolerance).ToList();
        var weak = hits.Where(h => h.MatchScore < best - TieTolerance).ToList();

        var sb = new StringBuilder();
        if (strong.Count == 1)
        {
            sb.AppendLine("One asset matches the description clearly:");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"{strong.Count} assets match the description about equally well; use the one the report points to, and ask the reporter only if the report does not say:");
        }

        foreach (AssetSearchResult hit in strong)
        {
            sb.AppendLine(Row(hit));
        }

        if (weak.Count > 0)
        {
            sb.AppendLine("Weaker partial matches, listed for completeness:");
            foreach (AssetSearchResult hit in weak)
            {
                sb.AppendLine(Row(hit));
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string Row(AssetSearchResult hit) =>
        string.Create(CultureInfo.InvariantCulture, $"- {hit.Asset.Id} | {hit.Asset.Name} | {hit.Asset.Category} | {hit.Asset.SiteId} {hit.Asset.SiteName} | safety critical: {(hit.Asset.SafetyCritical ? "yes" : "no")} | match {hit.MatchScore:0.00}");
}
