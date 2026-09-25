# ADR 0003: Model the approval step as an Agent Framework workflow with checkpoints

## Status

Accepted.

## Context

Between proposing and executing sits a step that may wait for a person for minutes or days. The process handling a report must survive a restart during that wait without losing the proposals, the policy decisions or the reviewer's answer, and without running the model again.

## Decision

Report intake is an Agent Framework workflow with three executors and one request port:

1. `propose` runs the chosen system (agent or single call) against the report and emits the proposals with their usage and timing.
2. `govern` runs the guardrails, the risk score and the approval policy over every proposal and stores the resulting plan in workflow state.
3. The `approval` request port sends the gated actions out of the workflow as an `ApprovalRequest`. When no action needs a person, the request is empty and the host answers it at once with an empty response, so every run passes through the same port.
4. `finalize` reads the plan, applies the reviewer's decisions, executes what may execute, and yields the outcome.

The workflow runs with a checkpoint manager. In production configuration checkpoints go to a directory through the framework's JSON file store; tests use the in-memory store. When the run halts at the approval port, the host persists the request id and the `ApprovalRequest` next to the checkpoints. A later process can resume from the latest checkpoint, construct the response for that request id and continue to `finalize`. The integration tests dispose the host while a request is pending, create a new host over the same directory and complete the run.

## Alternatives considered

- A hand-written state machine with a pending-approvals table. More code to get wrong and no reuse of the framework's checkpointing and request types.
- Block the run until a person answers. Simple, but a restart during the wait loses the run.
- A cloud orchestration service for durability. Would have created billable resources; the file-based checkpoint store gives the same guarantee for the lab.

## Consequences

- Approval is durable: the model's work is kept, and a restart costs nothing but the resume.
- The proposal and the execution are separated by a workflow boundary as well as by code, which makes the separation visible in traces and in the demo.
- Workflow executors must declare the message types they send and the outputs they yield; a mismatch fails at run time, so the integration tests cover every path including the empty request.
- Resuming does not replay the request event, so the host keeps its own small record of the pending request. This is a known shape of the framework's checkpoint model, not a workaround for a bug.
- The intake service treats a workflow run that fails for a transient reason (network, timeout) as retryable with backoff and jitter, and a budget refusal as final, so a run never waits on a quota.
