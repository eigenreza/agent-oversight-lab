using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Oversight.Eval.Traces;

/// <summary>Reads and appends the JSON Lines trace files of one run. Files are append-only so a run can resume.</summary>
public sealed class TraceWriter(string runDirectory)
{
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private static readonly JsonSerializerOptions PrettyJson = new(Json) { WriteIndented = true };

    public string RunDirectory { get; } = runDirectory;

    public string PathFor(string systemId) => Path.Combine(RunDirectory, systemId + ".jsonl");

    public HashSet<string> ExistingReportIds(string systemId)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string path = PathFor(systemId);
        if (!File.Exists(path))
        {
            return ids;
        }

        foreach (string line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                if (document.RootElement.TryGetProperty("report_id", out JsonElement id) && id.GetString() is string reportId)
                {
                    ids.Add(reportId);
                }
            }
            catch (JsonException)
            {
                // A torn last line from an interrupted run is simply rerun.
            }
        }

        return ids;
    }

    public async Task AppendAsync(string systemId, ReportTrace trace, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(RunDirectory);
        string line = JsonSerializer.Serialize(trace, Json) + "\n";
        await File.AppendAllTextAsync(PathFor(systemId), line, new UTF8Encoding(false), cancellationToken);
    }

    public async Task WriteManifestAsync(RunManifest manifest, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(RunDirectory);
        await File.WriteAllTextAsync(Path.Combine(RunDirectory, "run.json"), JsonSerializer.Serialize(manifest, PrettyJson) + "\n", new UTF8Encoding(false), cancellationToken);
    }

    public static IReadOnlyList<ReportTrace> Read(string path)
    {
        var traces = new List<ReportTrace>();
        foreach (string line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            ReportTrace? trace = JsonSerializer.Deserialize<ReportTrace>(line, Json);
            if (trace is not null)
            {
                traces.Add(trace);
            }
        }

        return traces;
    }

    public static IReadOnlyList<ReportTrace> ReadRun(string runDirectory) =>
        Directory.EnumerateFiles(runDirectory, "*.jsonl").OrderBy(p => p, StringComparer.Ordinal).SelectMany(Read).ToList();
}
