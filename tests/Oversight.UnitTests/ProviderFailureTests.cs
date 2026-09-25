using Oversight.Agents.Providers;

namespace Oversight.UnitTests;

public sealed class ProviderFailureTests
{
    [Theory]
    [InlineData(401, "Unauthorized", ProviderFailureKind.Authentication)]
    [InlineData(403, "Forbidden", ProviderFailureKind.Authentication)]
    [InlineData(408, "Request timeout", ProviderFailureKind.Transient)]
    [InlineData(500, "Internal server error", ProviderFailureKind.Transient)]
    [InlineData(503, "Service unavailable", ProviderFailureKind.Transient)]
    [InlineData(400, "Bad request", ProviderFailureKind.Permanent)]
    [InlineData(413, "Request too large", ProviderFailureKind.Permanent)]
    public void Status_codes_sort_into_kinds(int status, string message, ProviderFailureKind expected)
    {
        Assert.Equal(expected, ProviderFailure.Classify(status, message));
    }

    [Fact]
    public void A_per_minute_rate_limit_is_transient()
    {
        const string message = "Rate limit of 15 per 60s exceeded for UserByModelByMinute. Please wait 47 seconds before retrying.";

        Assert.Equal(ProviderFailureKind.Transient, ProviderFailure.Classify(429, message));
        Assert.False(ProviderFailure.IsDailyLimitMessage(message));
    }

    [Fact]
    public void A_daily_rate_limit_is_final_for_the_day()
    {
        const string message = "Rate limit of 150 per 86400s exceeded for UserByModelByDay. Please wait 54312 seconds before retrying.";

        Assert.Equal(ProviderFailureKind.DailyQuota, ProviderFailure.Classify(429, message));
        Assert.True(ProviderFailure.IsDailyLimitMessage(message));
    }

    [Fact]
    public void Daily_and_per_minute_messages_of_a_hosted_tier_are_told_apart()
    {
        const string daily = "Rate limit reached for model `openai/gpt-oss-120b` in organization `org_x` service tier `on_demand` on tokens per day (TPD): Limit 200000, Used 199500, Requested 1200. Please try again in 1h2m.";
        const string minute = "Rate limit reached for model `openai/gpt-oss-120b` in organization `org_x` service tier `on_demand` on tokens per minute (TPM): Limit 8000, Used 7600, Requested 1200. Please try again in 4.5s.";

        Assert.Equal(ProviderFailureKind.DailyQuota, ProviderFailure.Classify(429, daily));
        Assert.Equal(ProviderFailureKind.Transient, ProviderFailure.Classify(429, minute));
    }

    [Fact]
    public void A_429_without_a_window_is_treated_as_transient()
    {
        Assert.Equal(ProviderFailureKind.Transient, ProviderFailure.Classify(429, null));
        Assert.Equal(ProviderFailureKind.Transient, ProviderFailure.Classify(429, "Too many requests"));
    }

    [Fact]
    public void Network_and_timeout_exceptions_are_transient_and_others_are_permanent()
    {
        Assert.Equal(ProviderFailureKind.Transient, ProviderFailure.Classify(new HttpRequestException("reset")));
        Assert.Equal(ProviderFailureKind.Transient, ProviderFailure.Classify(new TimeoutException("slow")));
        Assert.Equal(ProviderFailureKind.Transient, ProviderFailure.Classify(new TaskCanceledException("client timeout")));
        Assert.Equal(ProviderFailureKind.Permanent, ProviderFailure.Classify(new InvalidOperationException("bad plan")));
    }
}
