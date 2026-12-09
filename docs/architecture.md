# Architecture

The lab is one .NET solution that runs on a laptop. It contains a simulated operating environment (the enterprise systems of a synthetic equipment operator), an MCP tool server over them, two systems that propose actions (an agent and a single call baseline), a governance layer that decides what may execute, a durable intake workflow with a human approval step, an evaluation harness, and a web demo. This page shows the pieces at three levels of zoom, the data flows between them, and where trust boundaries sit.

## Context

```mermaid
flowchart LR
    reporter([Reporter in the field<br/>technician, vessel master, supervisor])
    coordinator([Intake coordinator<br/>reviews gated actions])
    reader([Reader of the results<br/>demo visitor])
    lab[Agent Oversight Lab<br/>intake agent, governance, enterprise systems, evaluation]
    model[(Model provider<br/>Ollama or Foundry Local on the laptop,<br/>Groq for the replicate and live demo)]

    reporter -- incident report by email --> lab
    lab -- reply or question --> reporter
    lab -- actions that need approval --> coordinator
    coordinator -- approve or reject --> lab
    lab -- chat completions with tool calls --> model
    reader -- browses recorded runs and figures --> lab
```

The reporter's email is untrusted input. Everything inside it, including attachments, is data the model reads, not instructions the system follows. The model provider is a second boundary: what comes back from it is a proposal, never an action.

## Containers

```mermaid
flowchart TB
    subgraph host[Lab host process]
        direction TB
        systems[Enterprise systems<br/>ASP.NET Core minimal API, OpenAPI, SQLite<br/>cases, assets, parts, orders, contacts, mail outbox]
        tools[MCP tool server<br/>official C# SDK over HTTP<br/>read and write tools, scopes, per-session state]
        agents[Proposers<br/>Agent Framework agent and single call baseline<br/>Microsoft.Extensions.AI chat clients]
        gov[Governance<br/>guardrails, risk score, approval policies,<br/>hash-chained audit log, redaction, budget guard]
        wf[Intake workflow<br/>Agent Framework workflow with checkpoints<br/>propose, govern, approval port, finalize]
        intake[Intake service<br/>bounded channel, retries, dead letter]
    end
    eval[Evaluation harness<br/>command line: data export, run, summarize<br/>JSON Lines traces, summary with intervals]
    analysis[Analysis script<br/>Python, pandas, matplotlib<br/>reads only results/]
    web[Web demo<br/>Blazor Server<br/>replay from results/, live mode behind the budget guard]
    provider[(Model provider<br/>OpenAI-compatible endpoint)]

    intake --> wf
    wf --> agents
    wf --> gov
    agents -- MCP over HTTP --> tools
    tools -- REST with idempotency keys --> systems
    gov -- execute approved actions --> tools
    agents -- chat completions --> provider
    eval --> host
    eval -- traces and summary --> analysis
    web -- reads --> eval
    web -- live mode --> host
```

| Container | Project | Interface it offers | Depends on |
|---|---|---|---|
| Enterprise systems | `Oversight.Systems` | REST with OpenAPI; 404, 409, 422, 429 | SQLite in memory |
| MCP tool server | `Oversight.Tools` | MCP over HTTP at `/mcp`, session header | systems client |
| Proposers | `Oversight.Agents` | `IIncidentSystem.RunAsync(report, context)` | `IChatClient`, MCP client |
| Governance | `Oversight.Governance` | `PolicyEngine`, `AuditLog`, `Redactor`, `BudgetGuard` | domain rules and policies |
| Intake workflow (orchestrates propose, govern, approve, finalize) | `Oversight.Workflow` | `IntakeWorkflowHost.StartAsync`, `RespondAsync`, `CanResumeAsync` | proposers, governance, tool sessions |
| Intake service | `Oversight.Intake` | `IntakeInbox.EnqueueAsync`, job states, dead letters | workflow host |
| Evaluation harness | `Oversight.Eval`, `Oversight.Eval.Core` | command line, `results/` files | all of the above, in process |
| Web demo | `Oversight.Web` | pages, OpenAPI reference | `results/` files, lab host for live mode |
| Domain and data | `Oversight.Domain`, `Oversight.Synthetic` | records, rules, risk, policies, generator | none |

## Components of the governance and workflow layer

```mermaid
flowchart LR
    subgraph propose[propose executor]
        sys[IIncidentSystem<br/>agent or single call]
        session[ToolSession in propose mode<br/>records proposals and provenance]
    end
    subgraph govern[govern executor]
        rules[Guardrails<br/>10 deterministic rules]
        risk[RiskScorer<br/>additive, 0 to 100]
        policy[IApprovalPolicy<br/>none, rules, type gate, risk gate, approve all]
        engine[PolicyEngine<br/>evaluates and audits]
    end
    port{{approval request port<br/>ApprovalRequest in, ApprovalResponse out}}
    subgraph finalize[finalize executor]
        exec[ActionExecutor<br/>ToolSession in execute mode,<br/>idempotency keys, placeholder binding]
    end
    audit[(AuditLog<br/>SHA-256 chain, redacted)]
    checkpoints[(Checkpoint store<br/>JSON files, pending request record)]

    sys --> session --> engine
    rules --> engine
    risk --> engine
    policy --> engine
    engine --> port --> exec
    engine --> audit
    exec --> audit
    port -.-> checkpoints
```

## Data flows

1. A report enters the intake inbox. The job key is report, system and policy, so a duplicate submission is ignored.
2. The propose executor registers a tool session for the report, builds the chat client (provider client wrapped by metering, cache, budget guard and telemetry), and runs the chosen proposer. Every write tool call becomes a `ProposedAction` with provenance; every tool call is logged on the session.
3. The govern executor runs the guardrails, the risk score and the policy over each proposal in order, stores the plan in workflow state and sends an `ApprovalRequest` through the port. An empty request is answered by the host at once.
4. A pending request is checkpointed. A reviewer answers through the host, which resumes the run after a restart if needed.
5. The finalize executor executes what may execute through a tool session in execute mode, binding placeholder ids to real ones, and yields the outcome. Every step has been appended to the audit log.
6. In the harness, step 2 is what runs against the model; steps 3 to 5 are replayed offline for every policy from the recorded traces to produce the summary.

## Trust boundaries

| Boundary | What crosses it | Control |
|---|---|---|
| Email to model | report body and attachments, untrusted text | the tool layer flags arguments that appear only in attachments and attachments with text addressed to the assistant; the risk score and the `untrusted-source` rule use those flags |
| Model to tools | tool calls with model-chosen arguments | schema validation by the MCP layer; write tools only record proposals; scopes limit which tools exist for the session |
| Proposals to systems | writes | guardrails, risk score, policy verdict, reviewer, idempotency keys; the executor is the only holder of an execute-mode session |
| Systems to outside world | replies and notifications | written to an outbox table, never sent by the lab |
| Lab to model provider | prompts with report text | redaction applies to logs and traces; hosted calls pass the budget guard and carry no secrets |
| Logs and results to readers | traces, audit entries, demo pages | redactor masks personal data and token-shaped strings; result files carry no machine names or paths |

## Cross-cutting concerns

- Observability: OpenTelemetry tracing over model calls, HTTP calls and the server, exported to the console or an OTLP endpoint when configured; per-run token and call accounting on every trace.
- Resilience: every model provider call runs inside a retry with exponential backoff and jitter and a circuit breaker (`ResilientChatClient`), so a provider that is down fails fast instead of being hammered; the systems HTTP client uses the standard resilience handler (retry, circuit breaker, timeout); the intake service retries transient workflow failures with exponential backoff and jitter and dead-letters the rest; the budget guard fails closed.
- Patterns in use: ports and adapters for providers and systems, the outbox for outgoing mail, retry with backoff and jitter, circuit breaking, typed results (`SystemsResult<T>`) for expected failures instead of exceptions.
- Decisions behind the shape are recorded in the [architecture decision records](adr/README.md).
