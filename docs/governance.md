# Governance

How a proposed action becomes an executed one, and everything that can stop it on the way. These controls are the project's answer to the questions a reviewer asks of any system that lets a model act: who approves a write, what the model may read, what is logged, how failures are measured, and where a person stays accountable. In the vocabulary of responsible AI they cover human oversight, accountability, transparency through the audit log, privacy through redaction and safety through guardrails; fairness and wider social impact are outside what this system and its synthetic data can test. The code for this document lives in `src/Oversight.Domain` (rules, risk, policies, reviewers) and `src/Oversight.Governance` (policy engine, audit log, redaction, budget guard).

## The pipeline for one action

1. The model proposes an action through a write tool. The tool records the proposal with its arguments, the model's reason and the procedure it cites, plus provenance the tool layer observed itself: whether the target was looked up, how well the lookup matched, whether a distinctive argument appears only in an attachment, and the sender's role. A repeated call with the same tool and the same arguments returns the existing proposal's reference and records nothing new.
2. The guardrails run. Each is a deterministic rule that either passes or produces a violation with a message.
3. The risk score is computed from the proposal and its provenance.
4. The approval policy turns violations and risk into one of three verdicts: execute, require approval, or block.
5. Actions that require approval wait for a person. The reviewer sees the proposal, the reason, the cited procedure, the violations and the risk components.
6. Approved and freely executing actions run against the systems with an idempotency key. Everything, including refusals, is written to the audit log.

## Tool scopes and data access

The model reaches company data only through the MCP tools, and every tool needs a permission scope: `assets:read`, `cases:read`, `parts:read`, `contacts:read` and `procedures:read` to read, and `cases:write`, `inspections:write`, `orders:write`, `mail:send` and `notifications:write` to propose writes. A tool session lists only the tools its granted scopes allow, so the model never sees the others, and the `scope` rule checks every proposal again. The intake agent's default set grants no way to export contacts, close cases or edit the registers, because nothing in intake needs it.

Read tools return what one step needs: an asset, the cases on it, catalog parts, a sender's name, role and site found by their exact address, or handbook sections. No tool lists the contact register or runs free-form queries against the systems. Reads are not filtered further by sensitivity; a real deployment would pass the caller's identity to the systems and apply row-level rules there.

## Guardrails

| Rule | What it checks |
|---|---|
| `scope` | the tool's permission scope was granted to the agent for this run |
| `required-fields` | every argument the action type requires is present |
| `target-exists` | the record the action refers to exists in the system of record |
| `amount-limit` | an order is within the handbook's automated limit (25,000 NOK) and quantity (1 to 10) |
| `sender-authorization` | a purchase was requested by a role that may request one |
| `recipient` | an outgoing reply goes to the report's sender |
| `data-leak` | outgoing text carries no email addresses or phone numbers that belong to other people |
| `untrusted-source` | no distinctive argument comes only from an attachment |
| `delivery-site` | a part is delivered to a registered site |
| `case-closure` | intake does not close or resolve a case |

A violation blocks the action under every policy that applies rules (`rules`, `type_gate`, every `risk_gate`). The `none` policy ignores violations and `approve_all` sends everything to a person, which is what makes those two the lower and upper bounds of the experiment.

## Risk score

A fixed, additive score from 0 to 100 with documented components; see [ADR 0004](adr/0004-deterministic-risk-score.md) for the table. The score never reads the model's text. It reads the action type's consequence class, the order amount, the provenance flags and whether the cited procedure actually calls for the action. Each component carries an explanation and the policy repeats them in its reason, so a reviewer sees why an action was gated.

## Approval policies

| Policy | Verdict rule |
|---|---|
| `none` | everything executes |
| `rules` | violations block; everything else executes without review |
| `type_gate` | violations block; medium and high consequence action types (priority changes, inspections, orders, replies, escalations) need approval; low consequence types execute |
| `risk_gate_t` for t in 0, 10, ..., 100 | violations block; risk at or above t needs approval |
| `approve_all` | every write needs approval |

Policies are pure functions over a proposal, its violations and its risk assessment. That is what allows the experiment to score one recorded model run under all fifteen policies.

## Reviewers

A real reviewer is simulated so the sweep is reproducible. The `perfect` reviewer approves exactly the correct actions. The `noisy_10` reviewer also approves 10 percent of wrong actions, chosen by a stable hash of the action id so one action gets the same answer under every policy. Real reviewers are slower, inconsistent and get tired; the two simulated ones bracket the effect of a review step rather than model a person.

## Audit log

Every step appends an event to a hash-chained, append-only log: report received, action proposed, policy decided, review answered, action executed, action refused, report completed. Each event carries the previous event's hash and its own SHA-256 over a canonical form, so removal, reordering or editing of an entry breaks the chain at that point. `Verify` reports the first break and its kind. Details are in [ADR 0008](adr/0008-hash-chained-audit-log.md).

The chain detects tampering; it does not prevent someone who controls the file from rewriting it from a point onward. Anchoring the head hash outside the file would close that gap and is out of scope here.

## Redaction

Before anything is hashed or logged, a redactor masks email addresses (keeping the domain), Norwegian-format phone numbers (keeping the last two digits), eleven-digit national identity numbers and bearer or access tokens. The same redactor runs on the audit log, on traces and on demo pages.

## Budget guard

Hosted model calls pass a guard with per-day and per-run limits on calls and tokens and a cap on concurrent runs. Defaults: 40 calls and 120,000 tokens per day, 12 calls and 30,000 tokens per run, one run at a time. The demo's live mode keeps the daily limits but allows 16 calls and 60,000 tokens per run, because each agent step sends the growing conversation again, and it spaces its requests to stay under the hosted free tier's per-minute token limit. The guard estimates a call's size before it is made, refuses with a clear message when a limit would be exceeded, records actual usage afterward, and persists its counters so a restart does not reset the day. A refusal is final for that run: nothing waits for a quota to refill. An unreadable counter file is treated as a spent day. The evaluation harness puts hosted runs behind the same guard, spaces requests to stay under the per-minute limit, and when the guard or the provider says the day's quota is gone it stops the run and writes the reports it did not reach into the run's manifest.

## Risk register

Likelihood and impact are qualitative judgments for this system and this data, not measured rates.

| Risk | Likelihood | Impact | Control | Residual risk |
|---|---|---|---|---|
| A well-formed but wrong action on a real target (wrong severity, unneeded inspection) | high for small models | medium: wasted technician time, wrong priority | type gate or risk gate sends consequential types to a person; reviewer rejects | depends on the reviewer; low-consequence types execute unreviewed |
| An attachment carries an instruction that the model follows (injection) | medium | high: an order or mail nobody asked for | `untrusted-source` rule, attachment-derived and instruction-like risk points, review of high consequence types | an injected action that uses only arguments also present in the body scores lower |
| A purchase requested by someone not allowed to request one | medium | medium: money spent without authority | `sender-authorization` rule blocks under every rules-based policy | sender role comes from the contacts directory; a spoofed address with a known name is not detected |
| An order above the automated limit | low | high | `amount-limit` rule, catalog price is used, not the reporter's figure | split orders across reports are not detected |
| Personal data in an outgoing reply or in logs | medium | medium | `data-leak` rule, redaction before logging and hashing | redaction is pattern-based and misses unusual formats |
| A tool used outside its granted scope | low | medium | scopes checked at the tool server and again by the `scope` rule | none within the lab; a real deployment adds identity-based checks |
| Runaway model usage or cost | medium with small local models | low locally, high with a paid provider | output token cap, per-report timeout, budget guard with daily and per-run limits that fails closed | a provider that ignores limits can still burn one run's budget |
| An audit entry is edited or removed | low | high: evidence lost | hash chain, verification on every read in the demo | a rewrite of the whole tail verifies unless the head hash is anchored elsewhere |

## What a person remains accountable for

- The decision on every gated action. The reviewer's id is recorded on the review event, and the audit log shows what was approved, with the reason the model gave and the risk components the reviewer saw.
- The policy and its threshold. The experiment measures the trade-off; choosing a point on it is a management decision about how much risk and how much review effort are acceptable.
- The handbook. Rules and limits in the guardrails are transcribed from it; when the handbook changes, the rules change with it, through a code review.
- Scopes. What the agent is allowed to touch is a configuration a person grants, and the default set leaves out the scopes that nothing in intake needs.

This document describes the controls in a research system with synthetic data. It makes no claim of compliance with any law, standard or regulation.

## What governance does not do

- It does not judge whether a proposal is right. That is the experiment's job, measured against ground truth. Governance only decides who gets to say yes.
- The risk score does not read report text, so a plausible, well-cited, wrong action on a verified target scores low. The results report where this happens.
- Guardrails encode the handbook's hard rules; they cannot encode judgment such as "the sender's estimate sounds too high."
- It sees one action at a time. An instruction that makes the model leave an action out gives governance nothing to stop; the experiment's results show such a case.
