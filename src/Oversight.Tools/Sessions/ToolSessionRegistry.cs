using System.Collections.Concurrent;

namespace Oversight.Tools.Sessions;

/// <summary>
/// Maps session ids to live sessions. The MCP client sends the id in a header when it connects, and the
/// server builds that connection's tool set around the matching session.
/// </summary>
public sealed class ToolSessionRegistry
{
    public const string HeaderName = "X-Oversight-Session";

    private readonly ConcurrentDictionary<string, ToolSession> _sessions = new(StringComparer.Ordinal);

    public ToolSession Register(ToolSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _sessions[session.Id] = session;
        return session;
    }

    public ToolSession? Find(string? id) => id is not null && _sessions.TryGetValue(id, out ToolSession? session) ? session : null;

    public bool Remove(string id) => _sessions.TryRemove(id, out _);

    public int Count => _sessions.Count;
}
