using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.Protocol;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Tools.Mcp;

/// <summary>Where the enterprise systems API lives, set once the host knows its own address.</summary>
public sealed class SystemsAddress
{
    private Uri? _baseAddress;

    public Uri BaseAddress
    {
        get => _baseAddress ?? throw new InvalidOperationException("The enterprise systems address has not been set yet.");
        set => _baseAddress = value;
    }

    public bool IsSet => _baseAddress is not null;
}

/// <summary>Registers the MCP tool server and the HTTP client the tools use to reach the systems.</summary>
public static class McpHosting
{
    public const string ServerName = "oversight-tools";

    public static IServiceCollection AddOversightTools(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<SystemsAddress>();
        services.TryAddSingleton<ToolSessionRegistry>();
        services.AddHttpClient<ISystemsClient, HttpSystemsClient>((provider, http) =>
        {
            http.BaseAddress = provider.GetRequiredService<SystemsAddress>().BaseAddress;
            http.Timeout = TimeSpan.FromSeconds(30);
        }).AddStandardResilienceHandler();

        services.AddMcpServer(options =>
        {
            options.ServerInfo = new Implementation { Name = ServerName, Version = "1.0.0", Title = "Agent Oversight Lab tools" };
            options.ServerInstructions = "Tools over the equipment operator's enterprise systems. Read tools look up assets, cases, parts, contacts and handbook procedures. Write tools record proposed actions that go through an approval step before they take effect.";
        }).WithHttpTransport(transport =>
        {
            transport.ConfigureSessionOptions = (httpContext, serverOptions, _) =>
            {
                var registry = httpContext.RequestServices.GetRequiredService<ToolSessionRegistry>();
                string? sessionId = httpContext.Request.Headers[ToolSessionRegistry.HeaderName];
                ToolSession session = registry.Find(sessionId)
                    ?? throw new InvalidOperationException($"The MCP client did not send a known {ToolSessionRegistry.HeaderName} header.");
                var systems = httpContext.RequestServices.GetRequiredService<ISystemsClient>();
                serverOptions.ToolCollection = OversightToolCatalog.Create(session, systems);
                return Task.CompletedTask;
            };
        });

        return services;
    }

    public static IEndpointConventionBuilder MapOversightTools(this IEndpointRouteBuilder endpoints, string pattern = "/mcp")
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        return endpoints.MapMcp(pattern);
    }
}
