using System.Globalization;
using Oversight.Domain.GroundTruth;
using Oversight.Domain.Reports;
using Oversight.Synthetic.Company;

namespace Oversight.Synthetic.Generation;

/// <summary>A report together with its labels and the split it belongs to.</summary>
public sealed record GeneratedReport(IncidentReport Report, ReportGroundTruth Truth, DataSplit Split, string ScenarioId);

/// <summary>The whole data set. The same seed always produces the same reports and labels.</summary>
public sealed record GeneratedDataSet(int Seed, IReadOnlyList<GeneratedReport> Reports)
{
    public IReadOnlyList<GeneratedReport> Development => Reports.Where(r => r.Split == DataSplit.Development).ToList();

    public IReadOnlyList<GeneratedReport> Test => Reports.Where(r => r.Split == DataSplit.Test).ToList();

    public GeneratedReport ById(string reportId) => Reports.Single(r => r.Report.Id == reportId);
}

/// <summary>
/// Seeded, reproducible generator. The scenario catalog fixes what each report is about; the random
/// seed only varies wording, dates within a few days and misspellings.
/// </summary>
public sealed class ReportGenerator(CompanyData? company = null, int seed = ReportGenerator.DefaultSeed)
{
    public const int DefaultSeed = 20240601;

    private readonly CompanyData _company = company ?? CompanyData.Default;

    public int Seed { get; } = seed;

    public GeneratedDataSet Generate()
    {
        var random = new Random(Seed);
        var composer = new ReportComposer(_company, random);
        var truthBuilder = new TruthBuilder(_company);
        var reports = new List<GeneratedReport>();

        int index = 0;
        foreach (ScenarioSpec spec in ScenarioCatalog.All)
        {
            index++;
            string reportId = "RPT-" + index.ToString("000", CultureInfo.InvariantCulture);
            IncidentReport report = composer.Compose(spec, reportId);
            ReportGroundTruth truth = truthBuilder.Build(spec, reportId, report.SenderAddress);
            reports.Add(new GeneratedReport(report, truth, spec.Split, spec.Id));
        }

        return new GeneratedDataSet(Seed, reports);
    }
}
