# ADR 0008: A hash-chained, append-only audit log

## Status

Accepted.

## Context

When an agent proposes writes to enterprise systems, the record of what was proposed, what the policy decided, who approved it and what actually executed is the evidence a later review relies on. That record must be complete, must not leak personal data from the reports, and must make silent editing or removal of an entry detectable.

## Decision

Governance appends one event per step to an audit log: report received, action proposed, policy decided, review answered, action executed, action refused, report completed. Each event has a sequence number, a kind, the report and action ids, an actor (`policy:<id>`, `reviewer:<id>`, `executor`, or the system), a summary and a sorted set of detail pairs.

Each event stores the hash of the previous event and its own SHA-256 over a canonical form of its fields, starting from a genesis hash of zeros. The log is a JSON Lines file, append only; the writer reloads an existing file and continues the chain. `Verify` walks the chain and reports the first break and why: a sequence gap means an entry was removed or reordered, a mismatching previous hash means the chain was cut, a recomputed hash that differs means an entry was edited.

The redactor runs before hashing. Email addresses, phone numbers, national identity numbers and bearer or access tokens are masked in summaries and details, so the log can be shown in the demo and committed with results.

## Alternatives considered

- A plain log file. Editable without trace.
- A database table with triggers that forbid updates and deletes. Protects against the application, not against someone with the file.
- Signed entries. Stronger, but needs key management; a chain plus an external anchor for the head hash gives most of the benefit with none of the key handling, and the anchor is the stated follow-up.

## Consequences

- The demo's audit page shows the chain and lets a visitor verify it, including a deliberately tampered copy that fails verification at the edited entry.
- Redaction before hashing means the stored text is what was hashed; verification never needs the unredacted data.
- A hash chain detects tampering, it does not prevent it. An attacker who rewrites the whole file from the edited entry onward produces a chain that verifies. Anchoring the head hash elsewhere (a signed timestamp, a second store) would close that gap and is out of scope here; the limitation is stated in the governance document.
- The chain is per log file. The lab uses one file per run or host, which is what the experiment needs.
