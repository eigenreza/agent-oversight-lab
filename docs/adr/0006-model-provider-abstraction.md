# ADR 0006: One chat client abstraction over local and hosted models

## Status

Accepted.

## Context

The experiment runs mainly on a local model so it costs nothing and can run for hours. A small replicate on a hosted model checks that the findings are not an artifact of one engine. The demo's live mode uses the hosted model too. Metering, caching and the budget guard must apply to every provider in the same way, and the agent code must not know which one is behind it.

## Decision

All model access goes through `IChatClient` from Microsoft.Extensions.AI. Providers are described by a small options record (endpoint, model id, environment variable for the key, output token limit) and built by one factory:

- Local models are served by Ollama through its OpenAI-compatible endpoint. The experiment uses a derived model defined in `eval/ollama/qwen2.5-7b.Modelfile` that sets a 12,288 token context and a 1,024 token output cap, because the server's default 4,096 token context silently cut the agent's prompts and the endpoint did not apply the output limit sent by the client.
- Foundry Local is supported through the same OpenAI-compatible path when its service is running.
- A hosted provider with an OpenAI-compatible endpoint, Groq's free tier, is used for the replicate and the demo's live mode, with the key read from an environment variable and never written to disk or logs. The hosted provider was replaced once during the project, when the first choice was retired by its operator; the change touched one options factory, the harness defaults and configuration, and no agent code.

Cross-cutting concerns are delegating chat clients composed around the provider client: metering (calls, tokens, time, cache hits), a response cache keyed by the full request so reruns are free, the budget guard, and OpenTelemetry instrumentation. The agent and the single call system see one `IChatClient` and nothing else.

## Alternatives considered

- Code against one provider's SDK. Lock-in, and metering, caching and budget logic would have to be repeated for each provider added later.
- A custom HTTP client for the chat completions API. Reinvents what Microsoft.Extensions.AI already provides, including the middleware pipeline.
- Ollama's native API through its own client, which accepts a context size per request. Would special-case one provider; a derived model definition keeps one code path for all providers.

## Consequences

- Switching providers is a command line option; traces record provider and model so results are never mixed up.
- Prompt caching behavior differs by provider and shows up as time per call, not as a code difference. The results report wall time and model time separately.
- Small local models have failure modes a hosted model does not (context cuts, runaway generation). Fixing them in the model definition rather than in code keeps the harness honest: the same prompts go to every provider.
- The abstraction is the only place a hosted token is handled, which makes the zero-cost rule enforceable in one spot.
