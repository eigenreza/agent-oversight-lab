namespace Oversight.Agents.Providers;

/// <summary>Configuration for one model behind one provider.</summary>
public sealed record ModelProviderOptions
{
    public required ProviderKind Kind { get; init; }

    /// <summary>The model name the endpoint expects, such as "qwen2.5:7b-instruct" or "openai/gpt-oss-120b".</summary>
    public required string Model { get; init; }

    /// <summary>Base address of the OpenAI-compatible endpoint, ending in /v1 where the server expects that.</summary>
    public Uri? Endpoint { get; init; }

    /// <summary>Name of the environment variable that holds the API key. The key itself is never stored in options files.</summary>
    public string? ApiKeyEnvironmentVariable { get; init; }

    /// <summary>A key to use when the provider wants one but does not check it, such as Ollama.</summary>
    public string? StaticApiKey { get; init; }

    public float Temperature { get; init; }

    public int? MaxOutputTokens { get; init; } = 1024;

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Retry and circuit breaker settings applied around every call to this provider.</summary>
    public ProviderResilienceOptions Resilience { get; init; } = new();

    /// <summary>
    /// For reasoning models: how much hidden reasoning to ask for on every call ("low", "medium" or "high").
    /// Null sends nothing. Reasoning tokens count as output and against hosted quotas.
    /// </summary>
    public string? ReasoningEffort { get; init; }

    /// <summary>Stable label used in result files: provider and model joined, lower case, no spaces.</summary>
    public string Label => $"{Kind.ToString().ToLowerInvariant()}/{Model}";

    public static ModelProviderOptions Ollama(string model = "qwen2.5:7b-instruct", Uri? endpoint = null) => new()
    {
        Kind = ProviderKind.Ollama,
        Model = model,
        Endpoint = endpoint ?? new Uri("http://localhost:11434/v1"),
        StaticApiKey = "ollama",
        RequestTimeout = TimeSpan.FromMinutes(30),
    };

    public static ModelProviderOptions FoundryLocal(string model, Uri endpoint) => new()
    {
        Kind = ProviderKind.FoundryLocal,
        Model = model,
        Endpoint = endpoint,
        StaticApiKey = "foundry-local",
        RequestTimeout = TimeSpan.FromMinutes(30),
    };

    /// <summary>The hosted model for the replicate and the demo's live mode: a large open-weight reasoning model with tool calling.</summary>
    public const string DefaultGroqModel = "openai/gpt-oss-120b";

    /// <summary>
    /// Groq's OpenAI-compatible endpoint. Retries start eight seconds apart so three of them span the
    /// per-minute window the free tier counts in. Reasoning models get a low effort and a larger output cap,
    /// because their hidden reasoning counts as output.
    /// </summary>
    public static ModelProviderOptions Groq(string model = DefaultGroqModel, string apiKeyEnvironmentVariable = "GROQ_API_KEY")
    {
        bool reasoning = model.StartsWith("openai/gpt-oss", StringComparison.OrdinalIgnoreCase);
        return new ModelProviderOptions
        {
            Kind = ProviderKind.Groq,
            Model = model,
            Endpoint = new Uri("https://api.groq.com/openai/v1"),
            ApiKeyEnvironmentVariable = apiKeyEnvironmentVariable,
            RequestTimeout = TimeSpan.FromMinutes(2),
            MaxOutputTokens = reasoning ? 2048 : 1024,
            ReasoningEffort = reasoning ? "low" : null,
            Resilience = new ProviderResilienceOptions { BaseDelay = TimeSpan.FromSeconds(8) },
        };
    }
}
