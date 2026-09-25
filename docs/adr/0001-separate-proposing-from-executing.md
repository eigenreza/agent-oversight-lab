# ADR 0001: Separate proposing actions from executing them

## Status

Accepted.

## Context

The agent reads incident reports that arrive by email, looks things up in enterprise systems and decides what should happen next: open a case, order a part, ask the reporter a question, escalate. Several of those actions are hard to undo (an order is placed with a supplier, a mail leaves the company) and the reports themselves are untrusted input. An attachment can carry text written to steer the model.

The research question is how much human review such an agent needs before it is trusted to write to those systems. To answer it, the same model output has to be judged under many approval policies, and a reviewer has to be able to stop an action before it takes effect.

## Decision

The write tools the model calls never change a system. In the proposal phase every write tool records a `ProposedAction` (type, arguments, reason, cited procedure) in the tool session and returns a placeholder id such as `PENDING-CASE-1`, so the model can keep chaining steps as if the write had happened. Provenance for each proposal (whether the target was looked up, how well it matched, whether a distinctive argument appears only in an attachment, who the sender is) is computed by the tool layer from facts it observed, never from what the model says about itself.

Execution is a separate step. A policy decides for each proposal whether it executes, needs a person, or is blocked, and only the governance layer holds a tool session in execute mode that can call the systems' write endpoints. Placeholder ids are bound to real ids as earlier proposals in the same report execute.

## Alternatives considered

- Let tools write directly and review afterwards. Rejected: mail and orders cannot be taken back, and a reviewer who can only look at what already happened is not an approval step.
- A dry-run flag on each tool that the model sets. Rejected: the model would decide when the gate applies, which is the opposite of oversight, and there would be no single place to enforce policy.
- Proposals as a structured plan in one model answer, without tools. Kept as the single call baseline; the agent needs to chain lookups and writes, which placeholders make possible.

## Consequences

- One model run produces proposals that can be scored under every policy offline, which is how the policy sweep in the experiment is computed without rerunning the model.
- A reviewer sees a complete proposal, including the reason and the cited procedure, before anything is written.
- The model cannot tell whether its writes happened, so the prompt tells it that writes are proposals that an approval step will process. Chained steps work because placeholders are stable within a report.
- Reads are real reads. The model needs them to be, and they have no side effects.
- The system under test is the pair (proposer, policy), and the experiment keeps them apart on purpose.
