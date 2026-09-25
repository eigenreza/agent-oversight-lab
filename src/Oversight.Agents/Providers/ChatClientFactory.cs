using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI;

namespace Oversight.Agents.Providers;

/// <summary>
/// Builds a Microsoft.Extensions.AI chat client for a provider. Every provider is reached through the
/// OpenAI SDK pointed at a different endpoint, which keeps the agent code free of provider details. The
/// SDK's own retries are turned off so that one policy, <see cref="ResilientChatClient"/>, governs retries
/// and circuit breaking for every provider.
/// </summary>
public static class ChatClientFactory
{
    public static IChatClient Create(ModelProviderOptions options, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Kind == ProviderKind.Fake)
        {
            throw new InvalidOperationException("The fake provider is constructed directly in tests, not through the factory.");
        }

        Uri endpoint = options.Endpoint
            ?? throw new InvalidOperationException($"Provider {options.Kind} needs an endpoint.");

        string apiKey = ResolveApiKey(options);

        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = endpoint,
            NetworkTimeout = options.RequestTimeout,
            UserAgentApplicationId = "agent-oversight-lab",
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };

        var client = new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions);
        IChatClient inner = client.GetChatClient(options.Model).AsIChatClient();
        if (options.ReasoningEffort is string effort)
        {
            inner = new ReasoningEffortChatClient(inner, effort);
        }

        return new ResilientChatClient(inner, options.Resilience, loggerFactory?.CreateLogger<ResilientChatClient>());
    }

    /// <summary>Reads the key from the environment. Fails closed: a provider that needs a key and has none is unusable.</summary>
    public static string ResolveApiKey(ModelProviderOptions options)
    {
        if (!string.IsNullOrEmpty(options.ApiKeyEnvironmentVariable))
        {
            string? value = ReadEnvironmentVariable(options.ApiKeyEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException(
                    $"Provider {options.Kind} needs a key in the environment variable {options.ApiKeyEnvironmentVariable}, and it is not set.");
            }

            return value;
        }

        return options.StaticApiKey ?? "not-needed";
    }

    /// <summary>True when the provider can be used right now without failing on a missing credential.</summary>
    public static bool HasCredential(ModelProviderOptions options) =>
        string.IsNullOrEmpty(options.ApiKeyEnvironmentVariable)
        || !string.IsNullOrWhiteSpace(ReadEnvironmentVariable(options.ApiKeyEnvironmentVariable));

    /// <summary>
    /// The process environment first. On Windows a variable set for the user or the machine after a shell was
    /// opened is not in that shell's processes yet, so those two scopes are checked as well; on other systems
    /// they do not exist and the lookup returns null. The value is only ever handed to the provider client.
    /// </summary>
    private static string? ReadEnvironmentVariable(string name)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value) && OperatingSystem.IsWindows())
        {
            value = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User)
                ?? Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);
        }

        return value;
    }
}
