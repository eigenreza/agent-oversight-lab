using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Oversight.Tools.Sessions;

namespace Oversight.Tools.Mcp;

/// <summary>
/// Connects to the tool server for one session and exposes the tools as functions a chat model can call.
/// The session id travels in a header, so the server knows which report each call belongs to.
/// </summary>
public sealed class OversightMcpClient : IAsyncDisposable
{
    private readonly McpClient _client;

    private OversightMcpClient(McpClient client, IReadOnlyList<McpClientTool> tools)
    {
        _client = client;
        Tools = tools;
    }

    public IReadOnlyList<McpClientTool> Tools { get; }

    public IReadOnlyList<AITool> AsAITools() => Tools.Cast<AITool>().ToList();

    public static async Task<OversightMcpClient> ConnectAsync(Uri endpoint, string sessionId, HttpClient? httpClient = null, ILoggerFactory? loggerFactory = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var options = new HttpClientTransportOptions
        {
            Endpoint = endpoint,
            Name = McpHosting.ServerName,
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { [ToolSessionRegistry.HeaderName] = sessionId },
        };
        var transport = httpClient is null
            ? new HttpClientTransport(options, loggerFactory)
            : new HttpClientTransport(options, httpClient, loggerFactory, ownsHttpClient: false);

        McpClient client = await McpClient.CreateAsync(
            transport,
            new McpClientOptions { ClientInfo = new Implementation { Name = "agent-oversight-lab", Version = "1.0.0" } },
            loggerFactory,
            cancellationToken);
        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
        return new OversightMcpClient(client, tools.ToList());
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();
}
