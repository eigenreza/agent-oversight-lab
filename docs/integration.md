# Integration

How the parts of the lab talk to each other, what configuration they read, and how to run them.

## Components and their contracts

| Component | Project | Contract |
|---|---|---|
| Enterprise systems | `Oversight.Systems` | ASP.NET Core minimal API with OpenAPI at `/openapi/v1.json`; SQLite in memory per host |
| Tool server | `Oversight.Tools` | MCP over HTTP at `/mcp`; tool collection chosen per `X-Oversight-Session` header |
| Agents | `Oversight.Agents` | `IChatClient` from Microsoft.Extensions.AI; agent built on Microsoft Agent Framework |
| Governance | `Oversight.Governance` | policy engine, audit log, redaction, budget guard |
| Workflow | `Oversight.Workflow` | Agent Framework workflow: propose, govern, approval port, finalize; JSON checkpoints |
| Intake | `Oversight.Intake` | bounded channel queue, retries with backoff and jitter, dead letter |
| Evaluation | `Oversight.Eval`, `Oversight.Eval.Core` | command line: `data export`, `run`, `summarize` |
| Demo | `Oversight.Web` | Blazor Server, replay from `results/`, live mode behind the budget guard |

The lab host (`LabHost` in `Oversight.Eval.Core`) starts the systems API and the tool server in one process on a loopback port, and everything else talks to them over HTTP exactly as a separate deployment would.

## Systems API

Write endpoints require an `Idempotency-Key` header. The same key with the same payload replays the stored response; the same key with a different payload returns 409. Unknown records return 404, invalid input and broken business rules return 422 with a problem details body, and a simple per-client rate limit returns 429. Outbound mail and notifications are recorded in tables rather than sent.

## Tool server

The agent reaches the systems only through MCP tools. A tool session is registered for each report run; the MCP client sends the session id in the `X-Oversight-Session` header and the server builds that session's tool collection, restricted to the granted scopes. Read tools call the systems API directly. Write tools record proposals in propose mode and call the API with an idempotency key in execute mode. A repeated call of the same write tool with the same arguments inside one session returns the first proposal's reference instead of recording a second proposal, so a model that calls a tool twice cannot produce two writes. The asset search ignores a site id that is not in the register and says so in its result, so a guessed site id widens the search instead of hiding the asset, and it says in words whether one asset matches clearly or several tie, which is what the handbook's ambiguity rule is about; weaker keyword overlaps are listed separately. Every call is logged on the session with its arguments, duration, result preview and error flag.

## Model providers

Providers are selected on the command line and described by `ModelProviderOptions`:

| Provider | Endpoint | Key | Notes |
|---|---|---|---|
| `ollama` | `http://localhost:11434/v1` | none | main local engine; use the derived model from `eval/ollama/qwen2.5-7b.Modelfile` |
| `foundry` | discovered from the Foundry Local service | none | started on demand; OpenAI-compatible |
| `groq` | Groq | `GROQ_API_KEY` | free tier; every call passes the budget guard and a request and token throttle. On Windows a variable set for the user or the machine is found even by shells opened before it was set |

Tokens come from environment variables or user secrets only. Nothing writes a token to disk, to a trace or to a log, and the redactor masks token-shaped strings in any text that is logged.

Every provider call goes through `ResilientChatClient`: transient failures (network errors, timeouts, 408, per-minute 429 and server errors) are retried up to three times with exponential backoff and jitter, inside a circuit breaker that opens for 30 seconds once half of the calls in a one-minute window have failed (after at least four calls). While the circuit is open, calls fail immediately instead of waiting on a provider that is down; the demo turns that into a visible fallback to replay. Budget refusals and invalid requests are never retried. The OpenAI SDK's own retries are switched off so one policy governs every provider.

## Workflow and intake

The intake service reads jobs from a bounded channel, runs each through the workflow host, and reacts to the outcome: completed, pending approval (the run is checkpointed and waits), or failed. Transient failures (network, timeout, I/O) retry up to three times with exponential backoff capped at 30 seconds plus up to 20 percent jitter. A budget refusal is final and the job is dead-lettered at once. A job is identified by report, system and policy, so the same report is never queued twice.

Checkpoints are written to the configured directory through the framework's JSON file store. A pending approval also writes `<run-id>.pending.json` with the request id and the approval request, which lets a new process resume and answer it.

## Telemetry

OpenTelemetry tracing covers the model calls (through the `UseOpenTelemetry` middleware), the HTTP calls to the systems and the ASP.NET Core server. `OVERSIGHT_TELEMETRY=console` prints spans to the console; `OVERSIGHT_TELEMETRY=otlp` exports to `OTEL_EXPORTER_OTLP_ENDPOINT`. With neither set, nothing is exported and nothing is slower.

## Running locally

```bash
dotnet build
dotnet test
dotnet run --project eval/Oversight.Eval -- run --system all --provider ollama --model oversight-qwen2.5-7b --split dev --dry-run
dotnet run --project src/Oversight.Web
```

`build.ps1` runs restore, build, tests and the analysis script in one go on Windows.

## Hosting the demo

The demo targets Azure App Service on the free Linux tier. `deploy/main.bicep` describes that one resource and nothing else, and the deployment workflow in `.github/workflows/deploy.yml` runs only when the repository variable `DEPLOY_ENABLED` is `true`. Live mode needs `GROQ_API_KEY` as an application setting on the web app; without it the demo runs in replay mode only.

## Connecting the same design to real systems

The tool layer is the integration boundary. Everything the agent knows about the enterprise systems it learns through tools, and the tools talk to the systems through one `ISystemsClient` port with typed results. Connecting a real case system, a SaaS CRM or a data platform means writing an adapter for that port and keeping the rest.

- A case or ticketing system: implement the case, note, priority and inspection operations over its API. Idempotency keys map to the target's own deduplication feature where it has one, or to a local outbox table that records the key and the response before the call and replays it on retry.
- A SaaS CRM for contacts and suppliers: the read tools map to its search endpoints; sender roles come from its records instead of the seeded directory. Rate limits are handled by the resilience handler on the HTTP client, and the circuit breaker opens on repeated failures so the agent sees a typed error rather than a hang.
- A data platform for assets and parts: read tools become parameterized queries behind the same schemas. Nothing here writes to a data platform; if it did, the proposal mode would apply unchanged.
- Mail: the outbox table becomes a real outbox with a delivery worker; the agent still only records a proposal, and the worker sends after the policy decision.

What stays the same in every case: the tool schemas the model sees, the scopes, the proposal mode, the guardrails, the policy, the approval port and the audit log. What changes is below the port: authentication with the agent's own service identity and least privilege, pagination and field mapping, and the target's error vocabulary mapped onto 404, 409 and 422.
