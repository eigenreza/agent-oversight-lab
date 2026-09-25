# ADR 0005: The demo replays committed results by default and calls a model only within a budget

## Status

Accepted.

## Context

The project ships a small web demo so a reader can follow a report through proposal, policy, review and execution, and see the experiment's figures. The demo runs on a free hosting tier with no GPU and no paid model access. A page that depended on a live model would be slow, would fail whenever a free quota ran out, and would show different results on every visit.

## Decision

The demo is replay first. Every page reads from the results files committed with the repository: the traces of the frozen test run, the summary with intervals, and the figures the analysis script drew. Visitors see exactly the data the written results are based on.

A live mode exists for one report at a time. It calls a hosted model through the same provider abstraction as the harness, and only when a token is configured in the hosting environment. Every live call passes the budget guard, which caps calls and tokens per day and per run and refuses when the cap is reached. A refusal is shown on the page as a plain message; nothing waits for a quota to refill.

Every page starts with two short sections, what you are looking at and how to read it, and states the size of the sample behind any number.

## Alternatives considered

- A live model on every visit. Slow on a free tier, fails when a quota runs out, and shows different results each time.
- Static screenshots of the results. Nothing to interact with and no way to verify an audit chain or step through a report.
- A live-only demo on a hosted model with a paid plan. Ruled out by the zero-cost constraint.

## Consequences

- The demo is fast, deterministic and free to host, and it still shows the real thing: the recorded model behavior, the policy decisions and the audit trail.
- A visitor cannot type an arbitrary report in the default mode. That is deliberate; the project is a measured experiment, not a chat box.
- Live mode shows that the pipeline runs end to end against a hosted model, within a cap that keeps the cost at zero.
- Results files are part of the repository and the demo does not recompute them, so the figures a reader sees in the documentation and in the demo are the same files.
