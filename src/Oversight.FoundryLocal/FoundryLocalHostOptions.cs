namespace Oversight.FoundryLocal;

/// <summary>Settings for running a Foundry Local model in this process.</summary>
public sealed record FoundryLocalHostOptions
{
    /// <summary>Catalog alias, such as "qwen2.5-7b".</summary>
    public string ModelAlias { get; init; } = "qwen2.5-7b";

    /// <summary>Substring that the chosen variant id must contain. CPU variants run everywhere.</summary>
    public string VariantFilter { get; init; } = "generic-cpu";

    /// <summary>Where downloaded models are kept. Null means the SDK default for this application.</summary>
    public string? ModelCacheDirectory { get; init; }

    /// <summary>Loopback address for the OpenAI-compatible service the SDK starts.</summary>
    public string ServiceUrl { get; init; } = "http://127.0.0.1:5273";

    /// <summary>
    /// Whether to download and register hardware execution providers. Off by default: the CPU provider is
    /// always available, and a failing GPU provider must not stop the run.
    /// </summary>
    public bool RegisterExecutionProviders { get; init; }
}
