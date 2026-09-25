# Architecture decision records

Short records of the decisions that shape the project, in the order they were made. Each one states the context, the decision and what follows from it.

| Number | Decision |
|---|---|
| [0001](0001-separate-proposing-from-executing.md) | Separate proposing actions from executing them |
| [0002](0002-tools-through-mcp-with-scopes.md) | Expose enterprise systems to the agent through MCP tools with explicit scopes |
| [0003](0003-approval-as-a-checkpointed-workflow.md) | Model the approval step as an Agent Framework workflow with checkpoints |
| [0004](0004-deterministic-risk-score.md) | A deterministic, additive risk score |
| [0005](0005-replay-first-demo.md) | The demo replays committed results by default and calls a model only within a budget |
| [0006](0006-model-provider-abstraction.md) | One chat client abstraction over local and hosted models |
| [0007](0007-sqlite-for-the-simulated-systems.md) | SQLite behind the simulated enterprise systems |
| [0008](0008-hash-chained-audit-log.md) | A hash-chained, append-only audit log |
| [0009](0009-agent-framework-as-the-agent-runtime.md) | The Microsoft Agent Framework as the agent runtime |
| [0010](0010-results-text-points-at-generated-tables.md) | The results text points at generated tables instead of quoting numbers |
| [0011](0011-findings-after-the-frozen-run-are-reported-not-fixed.md) | Findings that surface after the frozen test run are reported, not fixed |
