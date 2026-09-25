using System.ClientModel;
using System.ClientModel.Primitives;

namespace Oversight.Agents.Providers;

/// <summary>How a failed provider call should be treated by the caller.</summary>
public enum ProviderFailureKind
{
    /// <summary>Worth retrying after a short wait: network errors, timeouts, server errors and per-minute rate limits.</summary>
    Transient,

    /// <summary>The provider's daily quota is used up. Retrying within the day cannot succeed; a run should stop and record where it got to.</summary>
    DailyQuota,

    /// <summary>The credential was refused. Nothing in this process will succeed until it is fixed.</summary>
    Authentication,

    /// <summary>Final for this call only, such as an invalid request.</summary>
    Permanent,
}

/// <summary>
/// Sorts provider failures into the kinds the resilience layer and the evaluation harness act on. Hosted
/// free tiers answer both a burst and an exhausted day with HTTP 429; the message tells them apart, and
/// only the burst is worth a retry.
/// </summary>
public static class ProviderFailure
{
    private static readonly string[] DailyLimitMarkers = ["86400s", "ByDay", "per day", "daily"];

    public static ProviderFailureKind Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            HttpRequestException => ProviderFailureKind.Transient,
            TimeoutException => ProviderFailureKind.Transient,
            TaskCanceledException => ProviderFailureKind.Transient,
            ClientResultException c => Classify(c.Status, c.Message + " " + ContentOf(c.GetRawResponse())),
            _ => ProviderFailureKind.Permanent,
        };
    }

    public static ProviderFailureKind Classify(int status, string? message) => status switch
    {
        401 or 403 => ProviderFailureKind.Authentication,
        429 => IsDailyLimitMessage(message) ? ProviderFailureKind.DailyQuota : ProviderFailureKind.Transient,
        408 or >= 500 => ProviderFailureKind.Transient,
        _ => ProviderFailureKind.Permanent,
    };

    /// <summary>
    /// True when a rate limit message names a day-long window, for example "Rate limit of 150 per 86400s
    /// exceeded for UserByModelByDay". A per-minute message ("per 60s", "ByMinute") is not a daily limit.
    /// </summary>
    public static bool IsDailyLimitMessage(string? message) =>
        message is not null && DailyLimitMarkers.Any(marker => message.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static string ContentOf(PipelineResponse? response)
    {
        try
        {
            return response?.Content?.ToString() ?? string.Empty;
        }
        catch (InvalidOperationException)
        {
            // The body was not buffered; the message alone has to do.
            return string.Empty;
        }
    }
}
