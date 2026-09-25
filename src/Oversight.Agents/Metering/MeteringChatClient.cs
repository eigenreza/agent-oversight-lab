using System.Diagnostics;
using Microsoft.Extensions.AI;

namespace Oversight.Agents.Metering;

/// <summary>One model call as seen from the client side.</summary>
public sealed record ModelCallRecord(
    int Sequence,
    double DurationMs,
    long? InputTokens,
    long? OutputTokens,
    string? FinishReason,
    IReadOnlyList<string> ToolCalls,
    bool CacheHit,
    string? Error);

/// <summary>Totals for one run, plus every call behind them.</summary>
public sealed record RunUsage(
    int ModelCalls,
    int CacheHits,
    long InputTokens,
    long OutputTokens,
    double ModelTimeMs,
    IReadOnlyList<ModelCallRecord> Calls)
{
    public static RunUsage Empty { get; } = new(0, 0, 0, 0, 0, []);
}

/// <summary>Counts model calls, tokens and time for one run. Create one per report run.</summary>
public sealed class RunMeter
{
    private readonly List<ModelCallRecord> _calls = [];
    private readonly Lock _gate = new();

    public void Record(ModelCallRecord record)
    {
        lock (_gate)
        {
            _calls.Add(record);
        }
    }

    public int NextSequence()
    {
        lock (_gate)
        {
            return _calls.Count + 1;
        }
    }

    public RunUsage Snapshot()
    {
        lock (_gate)
        {
            return new RunUsage(
                _calls.Count,
                _calls.Count(c => c.CacheHit),
                _calls.Sum(c => c.InputTokens ?? 0),
                _calls.Sum(c => c.OutputTokens ?? 0),
                Math.Round(_calls.Sum(c => c.DurationMs), 1),
                _calls.ToList());
        }
    }
}

/// <summary>Chat client layer that records every call on a <see cref="RunMeter"/>.</summary>
public sealed class MeteringChatClient(IChatClient inner, RunMeter meter) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        int sequence = meter.NextSequence();
        var stopwatch = Stopwatch.StartNew();
        try
        {
            ChatResponse response = await base.GetResponseAsync(messages, options, cancellationToken);
            bool cacheHit = response.AdditionalProperties?.TryGetValue("cache_hit", out object? hit) == true && hit is true;
            var toolCalls = response.Messages
                .SelectMany(m => m.Contents.OfType<FunctionCallContent>())
                .Select(c => c.Name)
                .ToList();
            meter.Record(new ModelCallRecord(
                sequence,
                Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1),
                response.Usage?.InputTokenCount,
                response.Usage?.OutputTokenCount,
                response.FinishReason?.Value,
                toolCalls,
                cacheHit,
                null));
            return response;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            meter.Record(new ModelCallRecord(sequence, Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1), null, null, null, [], false, ex.GetType().Name + ": " + ex.Message));
            throw;
        }
    }
}
