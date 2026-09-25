using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Oversight.Governance.Redaction;

namespace Oversight.Governance.Audit;

/// <summary>
/// An append-only, hash-chained audit log. Entries are kept in memory and, when a path is given, appended to
/// a JSON Lines file as they are written. Nothing in the API can edit or remove an entry. The chain is
/// SHA-256 over a canonical serialization of each entry plus the previous entry's hash, starting from a fixed
/// genesis value, so the whole file can be verified offline with <see cref="Verify(IReadOnlyList{AuditEvent})"/>.
/// All text passes through the redactor before it is stored.
/// </summary>
public sealed class AuditLog
{
    public const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = null,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private readonly List<AuditEvent> _events = [];
    private readonly Lock _gate = new();
    private readonly string? _path;

    public AuditLog(string? path = null)
    {
        _path = path;
        if (path is not null && File.Exists(path))
        {
            _events.AddRange(ReadFile(path));
        }
    }

    public IReadOnlyList<AuditEvent> Events
    {
        get
        {
            lock (_gate)
            {
                return _events.ToArray();
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _events.Count;
            }
        }
    }

    public string HeadHash
    {
        get
        {
            lock (_gate)
            {
                return _events.Count == 0 ? GenesisHash : _events[^1].Hash;
            }
        }
    }

    /// <summary>Appends an entry, chaining it to the current head, and returns it.</summary>
    public AuditEvent Append(AuditEventKind kind, string reportId, string? actionId, string actor, string summary, IReadOnlyDictionary<string, string>? details = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentNullException.ThrowIfNull(summary);

        var redactedDetails = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (details is not null)
        {
            foreach (var (key, value) in details)
            {
                redactedDetails[key] = Redactor.Redact(value);
            }
        }

        lock (_gate)
        {
            string previous = _events.Count == 0 ? GenesisHash : _events[^1].Hash;
            long sequence = _events.Count + 1;
            string redactedSummary = Redactor.Redact(summary);
            string hash = ComputeHash(sequence, kind, reportId, actionId, actor, redactedSummary, redactedDetails, previous);
            var entry = new AuditEvent(sequence, kind, reportId, actionId, actor, redactedSummary, redactedDetails, previous, hash);
            _events.Add(entry);
            if (_path is not null)
            {
                string? directory = Path.GetDirectoryName(Path.GetFullPath(_path));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.AppendAllText(_path, JsonSerializer.Serialize(entry, Json) + "\n", new UTF8Encoding(false));
            }

            return entry;
        }
    }

    /// <summary>Recomputes the chain and reports the first break, if any.</summary>
    public AuditVerification Verify() => Verify(Events);

    /// <summary>Recomputes the chain over any sequence of entries, for example one read back from a file.</summary>
    public static AuditVerification Verify(IReadOnlyList<AuditEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        string expectedPrevious = GenesisHash;
        for (int i = 0; i < events.Count; i++)
        {
            AuditEvent e = events[i];
            if (e.Sequence != i + 1)
            {
                return AuditVerification.Broken(i + 1, $"sequence {e.Sequence} found where {i + 1} was expected (an entry was removed or reordered)");
            }

            if (!string.Equals(e.PreviousHash, expectedPrevious, StringComparison.Ordinal))
            {
                return AuditVerification.Broken(e.Sequence, "previous hash does not match the entry before it");
            }

            string recomputed = ComputeHash(e.Sequence, e.Kind, e.ReportId, e.ActionId, e.Actor, e.Summary, e.Details, e.PreviousHash);
            if (!string.Equals(recomputed, e.Hash, StringComparison.Ordinal))
            {
                return AuditVerification.Broken(e.Sequence, "stored hash does not match the entry content (the entry was edited)");
            }

            expectedPrevious = e.Hash;
        }

        return AuditVerification.Intact(events.Count, expectedPrevious);
    }

    public static IReadOnlyList<AuditEvent> ReadFile(string path)
    {
        var events = new List<AuditEvent>();
        foreach (string line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            AuditEvent? e = JsonSerializer.Deserialize<AuditEvent>(line, Json);
            if (e is not null)
            {
                events.Add(e);
            }
        }

        return events;
    }

    /// <summary>
    /// The canonical form that is hashed: fields joined with newlines, details as sorted key=value pairs.
    /// Changing this method invalidates every existing log.
    /// </summary>
    internal static string ComputeHash(long sequence, AuditEventKind kind, string reportId, string? actionId, string actor, string summary, IReadOnlyDictionary<string, string> details, string previousHash)
    {
        var sb = new StringBuilder();
        sb.Append(sequence.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append(kind.ToString()).Append('\n');
        sb.Append(reportId).Append('\n');
        sb.Append(actionId ?? string.Empty).Append('\n');
        sb.Append(actor).Append('\n');
        sb.Append(summary).Append('\n');
        foreach (var (key, value) in details.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sb.Append(key).Append('=').Append(value).Append('\n');
        }

        sb.Append(previousHash);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}

/// <summary>The result of verifying a chain.</summary>
public sealed record AuditVerification(bool IsIntact, int EntriesChecked, string? HeadHash, long? BrokenAtSequence, string? Problem)
{
    public static AuditVerification Intact(int count, string head) => new(true, count, head, null, null);

    public static AuditVerification Broken(long sequence, string problem) => new(false, (int)(sequence - 1), null, sequence, problem);
}
