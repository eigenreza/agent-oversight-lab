# The incident intake process

The simulated operator, a synthetic company built for this experiment, runs cranes, winches, pumps, generators and vessels across sites on the Norwegian coast. People in the field report incidents and damage by email: a technician notices a leak, a vessel master reports impact damage, a supervisor forwards a supplier's quote. Intake is the step that turns those emails into cases, inspections, orders and replies. This page shows who does what before and after the agent, and where a person still decides.

## Before automation

```mermaid
flowchart TD
    R[Reporter in the field<br/>sends an email] --> C[Intake coordinator<br/>reads the report]
    C --> L[Looks up the asset and<br/>any open case in the systems]
    L --> H[Reads the handbook:<br/>incident class, severity, priority]
    H --> D{What does the<br/>handbook call for?}
    D --> K[Opens or updates a case]
    D --> I[Requests an inspection]
    D --> O[Orders a part, if allowed]
    D --> E[Escalates to the duty manager]
    K --> Y[Replies to the reporter<br/>or asks for missing details]
    I --> Y
    O --> Y
    E --> Y
```

Everything is manual. The coordinator reads, looks up, classifies, acts and replies. Quality depends on how well they know the handbook and how busy the inbox is. Nothing is recorded about why a decision was taken beyond the case notes.

## After automation

```mermaid
flowchart TD
    R[Reporter sends an email] --> Q[Intake queue<br/>idempotent, with retries]
    Q --> A[Agent reads the report and<br/>looks things up through tools]
    A --> P[Agent proposes actions<br/>with reasons and cited procedures]
    P --> G[Guardrails and risk score<br/>deterministic]
    G --> PO{Approval policy}
    PO -->|execute| X[Actions execute against the systems]
    PO -->|require approval| HV[Coordinator reviews the gated actions<br/>approves or rejects each one]
    PO -->|block| B[Refused and recorded]
    HV --> X
    X --> Y[Reply leaves through the mail outbox]
    X --> AU[(Audit log<br/>hash chained)]
    B --> AU
    HV --> AU
```

The agent does the reading, the lookups and the first draft of every decision. The policy decides which of those drafts a person has to see. The coordinator's job changes from doing everything to deciding the cases that matter, with the agent's reasoning, the cited procedure and the risk components in front of them.

## Who does what

| Step | Before | After |
|---|---|---|
| Read the report and find the asset | coordinator | agent, through read tools |
| Classify severity and priority | coordinator, from memory of the handbook | agent, citing the handbook section it used |
| Decide the actions | coordinator | agent proposes; policy decides who approves |
| Approve consequential actions | nobody separately; the coordinator just does them | coordinator, for the actions the policy gates |
| Write to the systems | coordinator by hand | executor, with idempotency keys, after approval |
| Reply to the reporter | coordinator | drafted by the agent, sent after approval under gating policies |
| Keep a record | case notes | audit log with every proposal, decision, approval and execution |

## Where a person decides

- Every action the policy gates waits for a named reviewer. Under the type gate that is every order, inspection, priority change, reply and escalation. Under a risk gate it is whatever scores at or above the threshold.
- The threshold itself. The experiment's trade-off curve is the input to that decision, not a replacement for it.
- Handbook changes. Rules in the guardrails follow the handbook and are changed by people.
- Anything the agent could not do: a blocked action or a failed run goes back to the coordinator as before.

## What the experiment measures about this process

Review load is the number of actions the coordinator has to look at per 100 reports. Unsafe writes are the actions that would have reached the systems under a policy without a person stopping them. The question the project asks is where on that curve a team should sit, and the answer depends on the model, the reviewer and the kinds of reports that arrive; see [experiment](experiment.md).
