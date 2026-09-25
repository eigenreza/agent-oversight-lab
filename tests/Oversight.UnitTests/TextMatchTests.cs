using Oversight.Systems.Search;

namespace Oversight.UnitTests;

public sealed class TextMatchTests
{
    [Fact]
    public void A_number_in_the_name_separates_sibling_assets()
    {
        double crane1 = TextMatch.Score("quay crane 1 Bergen Quay Base", "BGO-CRN-01", "Quay crane 1", "Crane", "Bergen Quay Base");
        double crane2 = TextMatch.Score("quay crane 1 Bergen Quay Base", "BGO-CRN-02", "Quay crane 2", "Crane", "Bergen Quay Base");

        Assert.Equal(1.0, crane1);
        Assert.True(crane2 < crane1, $"{crane2} should be below {crane1}");
    }

    [Theory]
    [InlineData("mooring winch berth B", "Mooring winch, berth B", "Mooring winch, berth A")]
    [InlineData("mooring winch berth A", "Mooring winch, berth A", "Mooring winch, berth B")]
    [InlineData("auxiliary engine 2", "Auxiliary engine 2", "Auxiliary engine 1")]
    public void A_single_letter_or_digit_separates_sibling_assets(string query, string wanted, string other)
    {
        double wantedScore = TextMatch.Score(query, "FIRST", wanted, "Winch", "Tromsø Harbor Terminal");
        double otherScore = TextMatch.Score(query, "SECOND", other, "Winch", "Tromsø Harbor Terminal");

        Assert.True(wantedScore > otherScore, $"{wantedScore} should beat {otherScore}");
    }

    [Fact]
    public void A_name_the_query_covers_completely_outranks_a_longer_name_with_the_same_words()
    {
        double crane = TextMatch.Score("quay crane 1 Bergen Quay Base", "BGO-CRN-01", "Quay crane 1", "Crane", "Bergen Quay Base");
        double pump = TextMatch.Score("quay crane 1 Bergen Quay Base", "BGO-PMP-01", "Hydraulic power pack pump, quay crane 1", "Pump", "Bergen Quay Base");

        Assert.Equal(1.0, crane);
        Assert.InRange(pump, 0.9, 0.99);
    }

    [Fact]
    public void A_description_without_the_distinguishing_word_ties()
    {
        double a = TextMatch.Score("mooring winch", "FIRST", "Mooring winch, berth A", "Winch", "Tromsø Harbor Terminal");
        double b = TextMatch.Score("mooring winch", "SECOND", "Mooring winch, berth B", "Winch", "Tromsø Harbor Terminal");

        Assert.Equal(a, b);
    }

    [Fact]
    public void Lower_case_single_letters_and_stop_words_are_ignored()
    {
        Assert.Equal(["pump", "leak"], TextMatch.Tokenize("a pump with a leak"));
    }
}
