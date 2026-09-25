# 0009 The Microsoft Agent Framework as the agent runtime

## Status

Accepted.

## Context

The agent system needs a loop that sends the report and the tool definitions to a model, runs the tool calls the model makes, feeds the results back and stops when the model answers in prose or a bound is reached. The approval step needs a workflow that can pause for a person, survive a restart and resume. Both could be written by hand over `IChatClient`, or taken from a framework.

## Decision

Use the Microsoft Agent Framework for both: `ChatClientAgent` with function invocation for the tool loop, and its workflow model (executors, request ports, checkpoint store) for the intake process with the human approval step. The framework sits on Microsoft.Extensions.AI, so the metering, caching, budget and resilience middleware written for this project apply to the agent unchanged, and the framework's own OpenTelemetry spans for agent and tool activity come for free.

## Alternatives considered

- A hand-written tool loop over `IChatClient`. Less code to learn and no framework version churn, but the loop bound, error handling, concurrent tool invocation and tracing would all be rewritten, and there would be no checkpointed workflow to build the approval step on.
- Semantic Kernel. Mature and .NET-first, with planners and plugins, but its agent and process features were being folded into the Agent Framework while this project was built; starting on the successor avoided a migration.
- LangGraph or another Python graph framework behind a service boundary. Strong checkpointing and a large ecosystem, but it would split the solution across two runtimes and put the governance layer on the wrong side of a network call; this project's evaluation and governance code is C# and the analysis is the only Python.

## Consequences

- The agent is a thin configuration over the framework (instructions, tools, temperature, iteration bound) plus one nudge for tool calls written as text; the project's own code concentrates on tools, governance and evaluation.
- The checkpointed approval step, including resume after a restart, is a framework feature exercised by the integration tests rather than custom infrastructure.
- Framework preview-to-release changes have to be tracked; the version is pinned centrally and upgrades go through the test suite.
- The design does not depend on the framework's hosted counterparts: the same agent runs against a local Ollama model, Foundry Local or a hosted endpoint through the provider abstraction in ADR 0006.
