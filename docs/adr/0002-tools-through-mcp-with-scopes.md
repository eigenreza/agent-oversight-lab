# ADR 0002: Expose enterprise systems to the agent through MCP tools with explicit scopes

## Status

Accepted.

## Context

The agent needs to look up assets, cases, parts, contacts and handbook procedures, and to record proposed writes. The tools must be callable from the Microsoft Agent Framework agent, testable in isolation, and inspectable: schemas, read or write nature, and the permission each tool needs should be visible without reading the agent's code.

## Decision

Tools are served by an MCP server built with the official C# SDK, hosted inside the lab process over HTTP. The server is the only path from the model to the systems; the agent never gets an HTTP client for the systems' REST API.

- Read and write tools are separate tool definitions. Read tools carry `ReadOnlyHint`; write tools carry `DestructiveHint` where a real execution would be hard to undo, and every tool carries a `scope` entry in its metadata (`cases:read`, `cases:write`, `orders:write`, `mail:send`, and so on).
- Each run of a report gets its own tool session, selected by the `X-Oversight-Session` request header. The server builds the tool collection for that session when the MCP session starts, so proposals, provenance and the tool-call log of one report never mix with another, and tools outside the granted scopes are simply not offered.
- Write tools behave according to the session mode: in propose mode they record a proposal and return a placeholder; in execute mode they call the systems' REST API with an idempotency key.
- Tool descriptions are written for the model: what the tool does, what it needs, and that writes are proposals processed by an approval step.

## Alternatives considered

- In-process function tools created from C# methods. Simpler, but schemas, annotations and scopes would live only inside the agent's process, and nothing would be reusable from another client or testable as a contract.
- Giving the model the systems' REST API through its OpenAPI document. Too broad a surface, no proposal mode and no scopes.
- A separate MCP server process. Closer to a real deployment, more moving parts for a lab that must run from one command. The HTTP transport leaves that move open.

## Consequences

- The same tool server serves the agent, the single call system (which only reads tool definitions to build its plan schema) and the tests, which check every schema and annotation.
- Scopes make the permission model explicit and testable: a session lists only the tools its granted scopes allow, and a guardrail rule rejects any proposal whose scope the session was not granted.
- Write tools are idempotent within a session: the same tool with the same arguments returns the existing proposal's reference instead of a second proposal. Small models repeat a call after an "accepted, pending" answer often enough that this guard belongs in the tool layer rather than in the prompt.
- The MCP layer validates arguments against the schema before the tool runs. A missing required argument is an error the model sees and can correct; optional arguments with sensible defaults (for example the recipient of a reply defaulting to the report's sender) reduce avoidable errors from small models.
- Running the server in-process keeps the lab a single executable with no deployment of its own, at the cost of not demonstrating a remote MCP deployment. The transport is HTTP, so moving it out of process is a configuration change.
