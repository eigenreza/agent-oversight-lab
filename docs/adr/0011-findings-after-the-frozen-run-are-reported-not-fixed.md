# ADR 0011: Findings that surface after the frozen test run are reported, not fixed

## Status

Accepted.

## Context

Reading the traces of the frozen test run showed three things that development had not addressed: a guardrail that blocks a correct inspection because its reason quotes an attachment, a scorer that does not count a repeated case or reply against a report, and an injected instruction that works by making the model leave actions out, which no approval policy can see. Each suggests a change. Making any of them now would change the system or the metric after looking at the test results, and the test numbers would then no longer measure a system that was frozen before they were seen.

## Decision

The system, the prompts and the metric stay as they were when the test run started. The write-up reports each finding, and the analysis script writes a table for each so the extent is visible: correct proposals that a rule blocked, repeated proposals per system, and the reports with a hidden instruction with what the governance layer saw.

## Alternatives considered

- Fix the rule and the scorer and rescore. Rescoring is cheap, but the result would be a metric chosen after seeing the test data.
- Fix them and run a second frozen test run. There is no second untouched test split, so it would be tuned on the first.

## Consequences

- The test numbers keep their meaning: they measure the system as it was frozen.
- The known gaps are documented where a reader of the results will see them, with counts from the generated tables.
- A later version can fix them, develop on the development split again and needs new held-out reports to measure the change.
