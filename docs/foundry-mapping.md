# Where this would sit in Microsoft Foundry

This project runs entirely on a laptop. The recorded runs use Ollama; Foundry Local is supported through the same OpenAI-compatible path, and a probe on the same laptop returned correct tool calls but processed prompts several times slower than Ollama on this hardware and reused no cached prompt between calls, so the experiment ran on Ollama with the same model family. The agent and workflow are built with the Microsoft Agent Framework, and no cloud resource of any kind was created for the project. The only hosted service it touches is Groq's free tier, for a small replicate and for the demo's live mode, under a budget guard.

This page maps the project's parts onto the managed services a team would use to run the same design in Microsoft Foundry. It is a reading guide, not a deployment record: none of the mappings below were exercised against a cloud environment.

| In this project | In Microsoft Foundry | What would change |
|---|---|---|
| Ollama and Foundry Local serve the model through an OpenAI-compatible endpoint | A model deployment from the Foundry model catalog | The provider options point at the deployment endpoint and key; the `IChatClient` abstraction stays, so the agent code does not change |
| `ChatClientAgent` from the Agent Framework running in the lab process | A hosted agent in Foundry Agent Service | The agent definition (instructions, tools) moves to the service; the proposal-only tool contract has to be kept, since the service would otherwise execute tool calls directly |
| MCP tool server hosted in process with per-session scopes | An MCP server registered as a tool for the agent, or Azure Functions behind the agent's tool definitions | Session scoping by header would become identity-based scoping; the tool schemas and annotations carry over |
| Agent Framework workflow with checkpoints for the approval wait | The same workflow code hosted in a durable process, or an orchestration that persists state between steps | The checkpoint store would be a durable cloud store instead of a directory |
| Custom evaluation harness and metrics | Foundry evaluations with built-in and custom evaluators | The ground truth and the policy sweep are specific to this experiment and would stay custom; built-in evaluators could add groundedness and relevance measures |
| OpenTelemetry tracing to console or an OTLP endpoint | Tracing to Application Insights through the Foundry tracing integration | Only the exporter changes |
| Deterministic guardrails, risk score and approval policies | Content filters and safety evaluations on the platform side, plus the same application-level policies | Platform filters cover harmful content; the governance here is about business risk and authority to act, which stays in the application |
| Hash-chained audit log in a JSON Lines file | An append-only store such as immutable blob storage, or a ledger table | The chain logic is the same; the anchor for the head hash becomes a real option |
| Budget guard with daily and per-run caps | Quotas and cost alerts on the deployment, plus the same guard in the application | The guard stays; platform quotas add a second line of defense |

## What does not map

- The simulated enterprise systems are test doubles. In a real deployment the tools would call the company's case, procurement and mail systems, and idempotency and permission scopes would be negotiated with those systems' owners.
- The simulated reviewers have no counterpart. A real approval step needs a user interface, notifications and an identity for the person who approves, which the workflow's approval port is designed to be wired to.
- The zero-cost constraint shaped the model choice. A hosted frontier model would change the proposal quality and therefore the trade-off curve; the experiment's method applies unchanged, its numbers do not.
