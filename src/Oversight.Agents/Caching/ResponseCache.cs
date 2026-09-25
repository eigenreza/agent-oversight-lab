using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Oversight.Agents.Caching;

/// <summary>
/// File-backed cache of model responses keyed by provider, model, prompt version and the full request.
/// A repeated run with identical inputs reads from disk and costs nothing, which is what makes the
/// evaluation reproducible and the free-tier replicate affordable.
/// </summary>
public sealed class ResponseCache(string directory)
{
    private static readonly JsonSerializerOptions Json = new(AIJsonUtilities.DefaultOptions) { WriteIndented = false };

    public string Directory { get; } = directory;

    public int Hits { get; private set; }

    public int Misses { get; private set; }

    public static string ComputeKey(string provider, string model, string promptVersion, IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var sb = new StringBuilder();
        sb.Append(provider).Append('|').Append(model).Append('|').Append(promptVersion).Append('\n');
        sb.Append(options?.Temperature?.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('|');
        sb.Append(options?.MaxOutputTokens?.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('|');
        sb.Append(options?.Instructions).Append('\n');
        if (options?.Tools is { Count: > 0 } tools)
        {
            foreach (AITool tool in tools)
            {
                sb.Append(tool.Name).Append(':').Append(tool.Description);
                if (tool is AIFunction function)
                {
                    sb.Append(':').Append(function.JsonSchema.GetRawText());
                }

                sb.Append('\n');
            }
        }

        foreach (ChatMessage message in messages)
        {
            sb.Append(message.Role.Value).Append(": ");
            foreach (AIContent content in message.Contents)
            {
                switch (content)
                {
                    case TextContent text:
                        sb.Append(text.Text);
                        break;
                    case FunctionCallContent call:
                        sb.Append("[call ").Append(call.Name).Append(' ').Append(JsonSerializer.Serialize(call.Arguments, Json)).Append(']');
                        break;
                    case FunctionResultContent result:
                        sb.Append("[result ").Append(JsonSerializer.Serialize(result.Result, Json)).Append(']');
                        break;
                    default:
                        sb.Append('[').Append(content.GetType().Name).Append(']');
                        break;
                }
            }

            sb.Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    public async Task<ChatResponse?> TryGetAsync(string key, CancellationToken cancellationToken)
    {
        string path = PathFor(key);
        if (!File.Exists(path))
        {
            Misses++;
            return null;
        }

        try
        {
            await using FileStream stream = File.OpenRead(path);
            ChatResponse? response = await JsonSerializer.DeserializeAsync<ChatResponse>(stream, Json, cancellationToken);
            if (response is null)
            {
                Misses++;
                return null;
            }

            Hits++;
            response.AdditionalProperties ??= [];
            response.AdditionalProperties["cache_hit"] = true;
            return response;
        }
        catch (JsonException)
        {
            Misses++;
            return null;
        }
    }

    public async Task StoreAsync(string key, ChatResponse response, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        string path = PathFor(key);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        await using (FileStream stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, response, Json, cancellationToken);
        }

        File.Move(temp, path, overwrite: true);
    }

    private string PathFor(string key) => Path.Combine(Directory, key[..2], key + ".json");
}

/// <summary>Chat client layer that answers from the <see cref="ResponseCache"/> when it can and fills it when it cannot.</summary>
public sealed class CachingChatClient(IChatClient inner, ResponseCache cache, string provider, string model, string promptVersion) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        string key = ResponseCache.ComputeKey(provider, model, promptVersion, list, options);
        ChatResponse? cached = await cache.TryGetAsync(key, cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        ChatResponse response = await base.GetResponseAsync(list, options, cancellationToken);
        await cache.StoreAsync(key, response, cancellationToken);
        return response;
    }
}
