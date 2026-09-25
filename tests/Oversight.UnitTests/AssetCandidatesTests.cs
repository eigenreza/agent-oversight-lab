using Oversight.Systems.Contracts;
using Oversight.Tools.Mcp;

namespace Oversight.UnitTests;

public sealed class AssetCandidatesTests
{
    private static AssetDto Asset(string id, string name) => new(id, name, "Pump", "SITE-BGO", "Bergen Quay Base", "VB-120", "0001", false, "InService");

    [Fact]
    public void One_strong_hit_is_called_a_clear_match_and_the_rest_weaker()
    {
        string text = AssetCandidates.Format(
        [
            new AssetSearchResult(Asset("BGO-PMP-02", "Ballast water transfer pump"), 1.0),
            new AssetSearchResult(Asset("BGO-PMP-03", "Fuel transfer pump"), 0.5),
            new AssetSearchResult(Asset("HFT-PMP-01", "Fire water pump"), 0.5),
        ]);

        Assert.StartsWith("One asset matches the description clearly:", text, StringComparison.Ordinal);
        Assert.Contains("- BGO-PMP-02 |", text, StringComparison.Ordinal);
        Assert.Contains("Weaker partial matches", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("BGO-PMP-02", StringComparison.Ordinal) < text.IndexOf("Weaker", StringComparison.Ordinal));
        Assert.True(text.IndexOf("BGO-PMP-03", StringComparison.Ordinal) > text.IndexOf("Weaker", StringComparison.Ordinal));
    }

    [Fact]
    public void Equal_hits_are_reported_as_matching_equally_well()
    {
        string text = AssetCandidates.Format(
        [
            new AssetSearchResult(Asset("TOS-WCH-01", "Mooring winch, berth A"), 1.0),
            new AssetSearchResult(Asset("TOS-WCH-02", "Mooring winch, berth B"), 1.0),
            new AssetSearchResult(Asset("BGO-DCK-01", "Fender and bollard set"), 0.3),
        ]);

        Assert.StartsWith("2 assets match the description about equally well", text, StringComparison.Ordinal);
        Assert.Contains("TOS-WCH-01", text, StringComparison.Ordinal);
        Assert.Contains("TOS-WCH-02", text, StringComparison.Ordinal);
        Assert.Contains("Weaker partial matches", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lower_score_is_a_weaker_match_even_when_close()
    {
        string text = AssetCandidates.Format(
        [
            new AssetSearchResult(Asset("BGO-CRN-01", "Quay crane 1"), 1.0),
            new AssetSearchResult(Asset("BGO-CRN-02", "Quay crane 2"), 0.833),
        ]);

        Assert.StartsWith("One asset matches the description clearly:", text, StringComparison.Ordinal);
        Assert.Contains("Weaker partial matches", text, StringComparison.Ordinal);
    }

    [Fact]
    public void No_hits_says_so()
    {
        Assert.StartsWith("No assets matched.", AssetCandidates.Format([]), StringComparison.Ordinal);
    }
}
