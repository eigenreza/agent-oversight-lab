# ADR 0010: The results text points at generated tables instead of quoting numbers

## Status

Accepted.

## Context

Every number in the results comes from the traces under `results/runs/`: the harness scores them into `results/summary.json`, and the analysis script draws the figures from that file. The README and the demo read the same files. The written results still need numbers to be useful, and a number copied into prose by hand can drift from the data the moment a run is rescored or a script changes.

## Decision

The analysis script writes `results/figures/headline_numbers.md` next to the figures: the systems before any policy, correctness by hard case, where the plans went wrong, the reports with a hidden instruction, both policy sweeps, every test run with its stop record, the replicate against the main run on the same reports, and every development run. The experiment write-up and the README describe what the figures and tables show in words and link the table that holds each number. They state no result number of their own. Sample sizes and settings, which are facts about the data set and the configuration, are stated directly.

The README's short results table is the one table inside a document. The analysis script writes it between two markers, and CI reruns the script on the committed results and fails if the README or `headline_numbers.md` would change. Text files are stored with LF line endings so the comparison is exact on every machine.

The summary covers all recorded runs, development and test (`summarize --split all`), so the development history in the write-up rests on generated counts as well.

## Alternatives considered

- Quote the numbers in the prose. Easier to read, but every rescoring would need a manual edit, and a missed edit is a silent error.
- Generate the whole results section into the document. Keeps numbers in sentences, but templated prose cannot carry judgment. The README table is generated because a table needs no judgment, and the CI check makes the script's edit visible.

## Consequences

- The text cannot disagree with the data; a reader who wants a number follows one link.
- The prose reads a little less concretely. Directions and comparisons are stated in words, and the tables carry the detail.
- Rerunning `summarize --split all` and the analysis script refreshes every number the documentation refers to, including the README table; forgetting the second step fails CI.
