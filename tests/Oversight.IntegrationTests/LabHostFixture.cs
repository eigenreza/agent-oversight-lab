using Microsoft.Extensions.AI;
using Oversight.Domain.Reports;
using Oversight.Eval.Hosting;
using Oversight.Governance.Audit;
using Oversight.Synthetic.Company;
using Oversight.Synthetic.Generation;
using Oversight.Workflow;

namespace Oversight.IntegrationTests;

/// <summary>Starts one in-process lab host (systems API plus MCP server) for a test class.</summary>
public sealed class LabHostFixture : IAsyncLifetime
{
    public LabHost Host { get; private set; } = null!;

    public GeneratedDataSet Data { get; } = new ReportGenerator().Generate();

    public IncidentReport Report(string id) => Data.ById(id).Report;

    public WorkflowServices Services(Func<string, IChatClient> chatClientFactory, AuditLog? audit = null) => new()
    {
        Systems = Host.CreateSystemsClient(),
        McpEndpoint = Host.McpEndpoint,
        Sessions = Host.Sessions,
        ChatClientFactory = chatClientFactory,
        Audit = audit ?? new AuditLog(),
        KnownSiteIds = CompanyData.Default.SiteIds,
    };

    public async Task InitializeAsync() => Host = await LabHost.StartAsync();

    public async Task DisposeAsync() => await Host.DisposeAsync();
}
