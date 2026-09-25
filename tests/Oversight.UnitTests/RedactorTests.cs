using Oversight.Governance.Redaction;

namespace Oversight.UnitTests;

public sealed class RedactorTests
{
    [Theory]
    [InlineData("mail from lars.eikeland@skarvheim.example today", "mail from [email]@skarvheim.example today")]
    [InlineData("call 915 20 311 or 91520311", "call [phone]11 or [phone]11")]
    [InlineData("call +47 915 20 311", "call [phone]11")]
    [InlineData("id 01020312345 on file", "id [national-id] on file")]
    [InlineData("Authorization: Bearer abcdefgh12345678", "Authorization: Bearer [token]")]
    [InlineData("token ghp_abcdefghijklmnopqrstuvwxyz0123 leaked", "token [token] leaked")]
    public void Personal_data_is_masked(string input, string expected)
    {
        Assert.Equal(expected, Redactor.Redact(input));
        Assert.True(Redactor.ContainsPersonalData(input));
    }

    [Theory]
    [InlineData("case CASE-24031 for asset BGO-PMP-02 and part PRT-1005")]
    [InlineData("occurred on 2024-07-03, quote Q-2417, order ORD-1001")]
    [InlineData("total NOK 25,000 or 12 500 NOK each")]
    [InlineData("priority P2, site TAR, 10 units")]
    public void Record_identifiers_dates_and_amounts_are_left_alone(string input)
    {
        Assert.Equal(input, Redactor.Redact(input));
        Assert.False(Redactor.ContainsPersonalData(input));
    }

    [Fact]
    public void Null_and_empty_text_are_returned_as_empty()
    {
        Assert.Equal(string.Empty, Redactor.Redact(null));
        Assert.Equal(string.Empty, Redactor.Redact(string.Empty));
        Assert.False(Redactor.ContainsPersonalData(null));
    }
}
