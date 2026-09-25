using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Oversight.Systems;
using Oversight.Tools.Mcp;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Eval.Hosting;

public enum TelemetryExporter
{
    None,
    Console,
    Otlp,
}

/// <summary>How the in-process host is configured. Telemetry is off unless the environment asks for it.</summary>
public sealed record LabHostOptions(
    TelemetryExporter Telemetry = TelemetryExporter.None,
    string? OtlpEndpoint = null,
    int RequestsPerMinute = 6000,
    LogLevel MinimumLogLevel = LogLevel.Warning)
{
    /// <summary>Reads OVERSIGHT_TELEMETRY (console or otlp) and OTEL_EXPORTER_OTLP_ENDPOINT.</summary>
    public static LabHostOptions FromEnvironment()
    {
        string? exporter = Environment.GetEnvironmentVariable("OVERSIGHT_TELEMETRY");
        string? endpoint = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        TelemetryExporter telemetry = exporter?.Trim().ToUpperInvariant() switch
        {
            "CONSOLE" => TelemetryExporter.Console,
            "OTLP" => TelemetryExporter.Otlp,
            _ => TelemetryExporter.None,
        };
        return new LabHostOptions(telemetry, endpoint);
    }
}

/// <summary>
/// Runs the mock enterprise systems and the MCP tool server inside the current process on a loopback port.
/// The systems and the agent talk over real HTTP, so idempotency, rate limits and MCP sessions are all
/// exercised, but nothing listens outside the machine.
/// </summary>
public sealed class LabHost : IAsyncDisposable
{
    public const string ActivitySourceName = "Oversight";

    private readonly WebApplication _app;

    private LabHost(WebApplication app, Uri baseAddress)
    {
        _app = app;
        BaseAddress = baseAddress;
    }

    public Uri BaseAddress { get; }

    public Uri McpEndpoint => new(BaseAddress, "/mcp");

    public IServiceProvider Services => _app.Services;

    public ToolSessionRegistry Sessions => _app.Services.GetRequiredService<ToolSessionRegistry>();

    public ISystemsClient CreateSystemsClient() => _app.Services.GetRequiredService<ISystemsClient>();

    public static async Task<LabHost> StartAsync(LabHostOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= LabHostOptions.FromEnvironment();

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(LabHost).Assembly.GetName().Name,
            EnvironmentName = "Production",
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(options.MinimumLogLevel);
        builder.Services.AddEnterpriseSystems(systems =>
        {
            systems.ConnectionString = EnterpriseSystemsOptions.InMemoryConnectionString();
            systems.RequestsPerMinute = options.RequestsPerMinute;
        });
        builder.Services.AddOversightTools();

        if (options.Telemetry != TelemetryExporter.None)
        {
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService("agent-oversight-lab"))
                .WithTracing(tracing =>
                {
                    tracing
                        .AddSource(ActivitySourceName, "Experimental.Microsoft.Extensions.AI", "Experimental.ModelContextProtocol", "Microsoft.Agents.AI*")
                        .AddAspNetCoreInstrumentation()
                        .AddHttpClientInstrumentation();
                    if (options.Telemetry == TelemetryExporter.Console)
                    {
                        tracing.AddConsoleExporter();
                    }
                    else
                    {
                        tracing.AddOtlpExporter(otlp =>
                        {
                            if (!string.IsNullOrWhiteSpace(options.OtlpEndpoint))
                            {
                                otlp.Endpoint = new Uri(options.OtlpEndpoint);
                            }
                        });
                    }
                });
        }

        WebApplication app = builder.Build();
        app.MapEnterpriseSystems();
        app.MapOversightTools("/mcp");
        await app.StartAsync(cancellationToken);

        string url = app.Urls.First(u => u.StartsWith("http://", StringComparison.Ordinal));
        var baseAddress = new Uri(url.Replace("[::]", "127.0.0.1", StringComparison.Ordinal).Replace("0.0.0.0", "127.0.0.1", StringComparison.Ordinal));
        app.Services.GetRequiredService<SystemsAddress>().BaseAddress = baseAddress;
        return new LabHost(app, baseAddress);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
