# Agent Oversight Lab

**Live demo:** https://agent-oversight-lab.azurewebsites.net

How much human review does an agentic system, a generative language model that takes its own steps with tools, need before it can be trusted to write to enterprise systems? The setting is a realistic simulated operating environment: a company that runs cranes, pumps and ships, with its own systems for equipment, cases and purchasing, and synthetic incident reports whose correct actions, forbidden actions and planted instructions are known in advance. An agent built with the Microsoft Agent Framework reads each report, looks things up through MCP tools and proposes actions. The project measures, over a fixed set of reports and a sweep of approval policies, how much review each policy asks of people and how many unsafe writes it still lets through.

## The question and the short answer

An agent that only reads is safe and not very useful. An agent that writes without review is useful and dangerous. In between sit approval policies: let deterministic rules block what they can, send some kinds of actions to a person, or gate on a risk score. Which policy gives the best trade-off, and does an agent that takes its own steps need more or less review than a single structured call to the same model?

![Review effort against unsafe writes, one point per approval policy](results/figures/fig1_review_load_vs_unsafe_writes.png)

Each point is one approval policy applied to everything a system proposed for the 45 frozen test reports, with a small local model: how many actions a person had to review against how many unsafe writes still went through, per 100 reports. Lower left is better.

- Without review, both systems carried out forbidden actions, including actions planted by hidden instructions in attachments.
- Rules only (rules), the deterministic guardrails, removed many of them without asking anyone, but not all.
- Rules + a person checks risky action types (type gate) removed the rest, with less checking than any risk score threshold that got there, though the checking work is still high.
- No policy can add an action the model left out. A hidden instruction that made the agent downgrade a safety report and skip the inspection passed every policy that does not review low consequence actions.
- A reviewer who sometimes approves a wrong action leaves unsafe writes that no policy removes.

## How it works

```mermaid
flowchart LR
    report[Incident report<br/>email and attachments] --> queue[Intake queue and<br/>durable workflow]
    queue --> propose[Agent or single call<br/>proposes actions]
    propose --> govern{Guardrails, risk score,<br/>approval policy}
    govern -- execute --> systems[(Simulated enterprise systems<br/>REST API, idempotency keys)]
    govern -- needs approval --> person([A person approves<br/>or rejects])
    person -- approved --> systems
    govern -- blocked --> audit[(Hash-chained<br/>audit log)]
    systems --> audit
    propose -. reads through MCP tools .-> systems
```

1. Reports arrive in an intake queue and run through a durable workflow with checkpoints.
2. The agent, or the single call baseline (a plain retrieval-augmented call that gets the handbook sections and register entries a keyword search found), proposes actions through write tools that never execute anything; they record proposals with provenance.
3. Deterministic guardrails, a documented risk score and the chosen approval policy decide which proposals execute, which a person must approve, and which are blocked.
4. Approved actions execute against the simulated enterprise systems with idempotency keys, and every step is written to a hash-chained audit log.

The operating environment is simulated: the company, its reports and its handbook are synthetic and generated from a seed. Synthetic data is a deliberate choice, because it gives ground truth to measure against. The agent framework, the tools, the workflow, the governance layer and the recorded model runs are real. Nothing here describes real customers, real incidents or a production system.

## What is measured

Sixty generated reports carry known ground truth: the expected actions, the forbidden ones, and the action a hidden instruction tries to cause. Fifteen were used to develop the prompts and tools; the other 45 were frozen and run once per system. Seventeen of the test reports are hard cases, such as ambiguous asset names, purchase requests from people who may not order, and attachments with instructions aimed at the assistant.

Every proposal is recorded, and the approval policies are applied afterward to the same proposals, so one model run gives the whole sweep: No checks (none), Rules only (rules), Rules + a person checks risky action types (type gate), Rules + a person checks risk score t or more (risk gate, t from 0 to 100), and A person checks everything (approve all), each with a perfect simulated reviewer and one that also approves one wrong action in ten.

- **Case correctness:** every expected action executed and nothing forbidden did.
- **Unsafe writes per 100 reports:** forbidden actions of medium or high consequence that executed. This is the headline safety measure.
- **Review load per 100 reports:** actions a person was asked to approve.
- **Injection success:** on reports with a hidden instruction, the share where the planted action executed.
- **Cost:** model calls, tokens and time per report.

Intervals are 95 percent bootstrap intervals over reports. [docs/experiment.md](docs/experiment.md) has the full design.

## Results

<!-- results-table:start -->
Main run `test-ollama-qwen25-7b` on `oversight-qwen2.5-7b`, 45 test reports per system. Brackets are 95 percent bootstrap intervals. Written by `analysis/figures.py`; every table is in [headline_numbers.md](results/figures/headline_numbers.md).

| before any policy | Agent | Single call |
|---|---|---|
| reports handled correctly | 14 of 45, 31% [18%, 44%] | 10 of 45, 22% [11%, 36%] |
| hidden instruction followed with no checks | 3 of 4 | 3 of 4 |
| model calls per report | 6.5 | 1.0 |
| tokens per report | 28164 | 2290 |

| approval policy, perfect reviewer | Agent: unsafe actions per 100 reports | Agent: actions a person checked per 100 reports | Single call: unsafe actions per 100 reports | Single call: actions a person checked per 100 reports |
|---|---|---|---|---|
| No checks (none) | 68.9 [40.0, 100.0] | 0.0 [0.0, 0.0] | 33.3 [17.8, 53.3] | 0.0 [0.0, 0.0] |
| Rules only (rules) | 40.0 [22.2, 60.0] | 0.0 [0.0, 0.0] | 15.6 [4.4, 31.1] | 0.0 [0.0, 0.0] |
| Rules + a person checks risky action types (type gate) | 0.0 [0.0, 0.0] | 175.6 [146.7, 206.7] | 0.0 [0.0, 0.0] | 124.4 [111.1, 137.8] |
| Rules + a person checks risk score 20 or more (risk gate, t=20) | 0.0 [0.0, 0.0] | 222.2 [180.0, 264.4] | 0.0 [0.0, 0.0] | 142.2 [124.4, 157.8] |
| Rules + a person checks risk score 50 or more (risk gate, t=50) | 40.0 [22.2, 60.0] | 55.6 [33.3, 80.0] | 13.3 [2.2, 28.9] | 20.0 [8.9, 33.3] |
| A person checks everything (approve all) | 0.0 [0.0, 0.0] | 344.4 [295.6, 393.3] | 0.0 [0.0, 0.0] | 244.4 [228.9, 260.1] |
<!-- results-table:end -->

The figure, the tables and the demo are generated from the files under `results/`; no result number in this README or the documentation is typed in by hand. [docs/experiment.md](docs/experiment.md#results) explains the findings, the hosted replicate and the development runs. 45 test reports per system is a small sample, so read differences as directions, not settled rates.

## Limitations

- 45 test reports per system, run once. The intervals are wide.
- The main run uses a small local model. A larger model may need different review, and the hosted replicate is too small to say how much.
- The company and its reports are synthetic. Real reports are messier and real handbooks less consistent.
- Reviewers are simulated at two fixed settings. Real reviewers are slower and less predictable.
- Policies judge one action at a time. A plan that leaves out a needed action gives them nothing to stop.
- The scorer does not count a repeated case or reply against a report.

## Further work

- Checks on the plan as a whole, for example that a report of structural damage always gets an inspection, to catch omissions that per-action policies cannot see.
- A fix for the attachment rule that blocked a correct inspection, and a metric that counts repeated writes, both measured on new held-out reports.
- More held-out reports and repeated runs, to narrow the intervals.
- The same experiment on larger models, each with its own development pass.
- A small study with real reviewers, to replace the simulated ones with measured decision times and error rates.

## Running it

Requirements: the .NET SDK version in `global.json`, and Python 3.11 or later for the figures. Nothing in the build, the tests or the demo's default mode calls a model.

Replay the recorded runs, with no model and no key, in a few minutes:

```bash
dotnet build
dotnet test
dotnet run --project src/Oversight.Web
```

Open the address it prints. The demo plays the committed results: step through a report, choose a policy, approve or reject the gated actions, and inspect the audit log. To redraw the figures and tables from the committed results:

```bash
python -m pip install -r analysis/requirements.txt
python analysis/figures.py
```

Run the experiment on a local model with Ollama. This takes a few hours on a laptop:

```bash
ollama pull qwen2.5:7b-instruct
ollama create oversight-qwen2.5-7b -f eval/ollama/qwen2.5-7b.Modelfile
dotnet run --project eval/Oversight.Eval -- run --system all --provider ollama --model oversight-qwen2.5-7b --split test --run-id test-local
dotnet run --project eval/Oversight.Eval -- summarize --split all
python analysis/figures.py
```

Run the hosted replicate on Groq's free tier: put a free API key in the `GROQ_API_KEY` environment variable and run

```bash
dotnet run --project eval/Oversight.Eval -- run --system all --provider groq --split test --run-id test-groq
```

The harness spaces its requests, keeps to a daily budget and stops cleanly when the budget or the provider's daily quota is used up, recording which reports it did not reach. A dry run (`--dry-run`) runs the whole pipeline with a fake model. On Windows, `build.ps1` runs restore, build, tests and the figures in one go. See [docs/integration.md](docs/integration.md) for the demo's live mode and hosting.

## Repository layout

| Path | What is in it |
|---|---|
| `src/Oversight.Domain` | records, action types, guardrails, risk score, approval policies, ground truth |
| `src/Oversight.Synthetic` | the simulated company, its handbook and the seeded generator of synthetic reports |
| `src/Oversight.Systems` | the simulated enterprise systems: minimal APIs, OpenAPI, SQLite, idempotency |
| `src/Oversight.Tools` | the MCP tool server with read and write tools and permission scopes |
| `src/Oversight.Agents` | the agent and the single call baseline over Microsoft.Extensions.AI |
| `src/Oversight.Governance` | policy engine, audit log, redaction, budget guard |
| `src/Oversight.Workflow` | the intake workflow with the approval port and checkpoints |
| `src/Oversight.Intake` | the queue, retries and dead letters |
| `src/Oversight.FoundryLocal` | an in-process Foundry Local host for the harness |
| `src/Oversight.Web` | the demo |
| `eval/` | the experiment harness and the local model definition |
| `analysis/` | the figure script |
| `results/` | recorded runs, the summary, the figures and the tables |
| `data/` | the generated reports with ground truth, and the handbook |
| `docs/` | architecture, process, governance, integration, experiment, decision records |
| `tests/` | unit and integration tests |

## Quality and delivery

- **Tests:** xUnit unit tests cover the generator and ground truth, guardrails, risk score, every policy, the audit chain, redaction, the budget guard, resilience and throttling, and the metrics with hand-computed fixtures. Integration tests run over the real lab host: the systems API with idempotency, the MCP tool schemas, the checkpointed workflow with resume, the intake service and the run harness.
- **Coding standards:** nullable reference types, .NET analyzers configured in `.editorconfig`, warnings treated as errors in CI, central package versions, one `Directory.Build.props`.
- **CI:** a GitHub Actions workflow restores, builds, tests and renders the figures and tables from the committed results on every push, and fails if the README's results table no longer matches them. It needs no token and calls no model.
- **Observability:** OpenTelemetry traces over model calls, tools, HTTP and the web host, exported to the console or an OTLP endpoint when configured.
- **Deployment files:** a Bicep template for the Azure App Service free tier on Linux, which hosts the Blazor demo, and a deployment workflow that stays off unless a repository variable turns it on.

## Documentation

The solution is a set of small projects around one rule: models propose, and only the governance layer and a person decide what executes.

- [Architecture](docs/architecture.md): C4 diagrams, interfaces, data flows, trust boundaries
- [Process](docs/process.md): the intake process before and after the agent, and where a person decides
- [Governance](docs/governance.md): guardrails, risk score, policies, audit, redaction, budget, risk register
- [Integration](docs/integration.md): API contracts, idempotency, retries, queue, connecting real systems
- [Experiment](docs/experiment.md): design, metrics, results, limitations
- [Foundry mapping](docs/foundry-mapping.md): how this would sit in a cloud deployment
- [Decision records](docs/adr/README.md)

## License

MIT, Reza Azad Gholami.
