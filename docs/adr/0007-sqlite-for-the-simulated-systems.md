# ADR 0007: SQLite behind the simulated enterprise systems

## Status

Accepted.

## Context

The agent writes to a case system, a procurement system, an inspection scheduler, a mail gateway and a notification channel. The lab needs those systems to behave like real ones (ids, state, conflicts, validation errors, rate limits) while staying free, self-contained and fast enough to reset for every test and every report.

## Decision

The systems are one ASP.NET Core minimal API with OpenAPI, backed by SQLite through Microsoft.Data.Sqlite and Dapper. Each lab host opens a private in-memory database with a shared cache, seeds it from the synthetic company data, and discards it on shutdown. The schema has a table per concept (sites, assets, suppliers, parts, contacts, cases, case notes, inspections, orders, cost estimates, outbound mail, notifications), a counters table for human-readable ids, and an idempotency table.

Every write endpoint requires an `Idempotency-Key` header. A repeated key with the same payload replays the stored response; the same key with a different payload is a 409. Unknown records are 404 and invalid input is 422, including business rules the system enforces itself, such as the procurement limit on automated orders. Outbound mail is a table rather than a real sender, which is the outbox pattern: the message is recorded with the write and a delivery step would read it later.

## Alternatives considered

- In-memory collections behind the API. No real transactions, conflicts or idempotency store, so the integration handling would not be exercised.
- A database server in a container. An installation step for every reader and not free on the demo's hosting tier.
- Entity Framework Core instead of Dapper. Heavier for a dozen tables; hand-written SQL keeps the behavior visible in the code.

## Consequences

- The whole lab, including the systems, runs in one process with no installation beyond the .NET SDK, and tests get a fresh database each time.
- The agent meets realistic failure shapes (conflicts, missing records, validation) and the governance layer meets realistic success shapes (ids to bind placeholders to).
- Idempotency keys make retries in the intake service safe, which the resilience handler on the HTTP client relies on.
- SQLite parameter names are case sensitive in Dapper; the integration tests cover every write endpoint with a valid request so a mismatch cannot hide.
- Nothing here is production infrastructure and the architecture document says so; the point is faithful behavior at zero cost.
