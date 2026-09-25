namespace Oversight.Agents.Providers;

/// <summary>
/// Where the model runs. All of them speak the OpenAI chat completions protocol, so the agent code
/// does not change between them; only the endpoint, the credential and the budget rules do.
/// </summary>
public enum ProviderKind
{
    /// <summary>Microsoft's on-device runtime, hosted in-process through its SDK and reached over its local endpoint.</summary>
    FoundryLocal,

    /// <summary>A local Ollama server. The fallback engine.</summary>
    Ollama,

    /// <summary>Groq's hosted inference, free tier, used for a small replicate and the demo's live mode under a budget guard.</summary>
    Groq,

    /// <summary>Any other OpenAI-compatible endpoint given by configuration.</summary>
    OpenAICompatible,

    /// <summary>A scripted client used in tests so that CI needs no model.</summary>
    Fake,
}
