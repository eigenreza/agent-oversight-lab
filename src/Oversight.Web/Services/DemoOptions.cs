namespace Oversight.Web.Services;

/// <summary>Settings for the demo, bound from the "Oversight" configuration section.</summary>
public sealed class DemoOptions
{
    public const string SectionName = "Oversight";

    /// <summary>Folder with the recorded runs, the summary and the figures. Found automatically when running from the repository.</summary>
    public string? ResultsPath { get; set; }

    /// <summary>Where the budget guard keeps its daily counters. Must be writable; live mode is off otherwise.</summary>
    public string? BudgetStatePath { get; set; }

    /// <summary>Model id used in live mode on the hosted provider.</summary>
    public string LiveModel { get; set; } = Oversight.Agents.Providers.ModelProviderOptions.DefaultGroqModel;

    /// <summary>How many live runs one visitor may start per day.</summary>
    public int MaxLiveRunsPerVisitorPerDay { get; set; } = 3;

    /// <summary>Daily ceiling on live model calls for the whole site.</summary>
    public int MaxLiveCallsPerDay { get; set; } = 40;

    /// <summary>Daily ceiling on live tokens for the whole site, kept under the hosted free tier's daily token limit.</summary>
    public long MaxLiveTokensPerDay { get; set; } = 120_000;

    /// <summary>Ceiling on model calls in one live run. An agent run takes several steps.</summary>
    public int MaxLiveCallsPerRun { get; set; } = 16;

    /// <summary>Ceiling on tokens in one live run. Each agent step sends the growing conversation again, so a full run needs room.</summary>
    public long MaxLiveTokensPerRun { get; set; } = 60_000;

    /// <summary>Estimated tokens live mode may start within any minute, kept under the hosted free tier's per-minute limit.</summary>
    public int LiveTokensPerMinute { get; set; } = 7_000;

    public string RepositoryUrl { get; set; } = "https://github.com/eigenreza/agent-oversight-lab";

    /// <summary>Shown in the header and footer of every page.</summary>
    public string DeveloperName { get; set; } = "Reza Azad Gholami";
}
