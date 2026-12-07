# Copilot: technical account and business value

## Technical: how it works

The Copilot is a **Semantic Kernel agent over owner-scoped application
services** — not a chatbot with database access. One production path:

```mermaid
flowchart LR
    U[User] --> A[CopilotAgent:\nclassify → route → tool-call loop]
    A --> T[Tools: Query + Planning + Action plugins]
    T --> S[Application services]
    S --> D[(User-filtered data)]
    D --> L[LLM composes answer]
```

- **Routing** (`CopilotAgent.ChatAsync`): one LLM call classifies the
  request into a lane (`greet` / `answer` / `act` / `meeting` /
  `outreach` / `unknown`); a second LLM call with function-calling
  answers. The classification also carries the person references and
  whether the message still refers to the person in focus, so stale
  focus never leaks into a new topic. No keyword or regex routing
  exists anywhere in the chat path.
- **Read tools** (12 capability classes, 37 `KernelFunction`s):
  `PeopleTools` (`QueryContacts` is the general contact finder every
  filter maps into), `ScoringTools` (queue, cadence, changes,
  explainers), `InteractionTools`, `OrganizationTools`,
  `EventTools`, `MeetingTools`, `MemoryTools` (context, goals,
  commitments, follow-ups), `OutreachTools`, `PreferenceTools`,
  `DigestTools`, `NetworkTools` (per-person context and the largest
  shared-context clusters), `ReviewTools`. Every tool inherits user
  isolation from the service it calls.
- **Write tools** (`ActionPlugin`): log interaction, record event, edit
  memory, create goal, create meeting draft, confirm findings, accept
  suggestions, save preferences, set/snooze/disable reminders. Every
  one takes an explicit `confirmed` flag: the model may set it only
  after the user confirmed in conversation, or when the message itself
  orders one concrete mutation. Two-step proposal tools
  (`ProposeReminder/ProposeCadence`) return a proposal first and write
  only on confirmation; unsupported schedules are rejected honestly via
  the deterministic `PreferenceScheduleParser`.
- **Planning tools** (`PlanningPlugin`): meeting briefs, call briefs
  (a non-persisting CallPrep preview), outreach batch previews, draft
  previews, plan suggestions, memory-gap proposals — all reviewable
  previews, none contacting anyone.
- **Provider setup**: per-user Gemini/OpenAI-compatible key, model, and
  base URL (`AiProviderSettings`, DataProtected at rest, never returned
  by the API). Unconfigured → 409 with setup guidance; provider outage
  → 503 with retry guidance; batches persist so review always survives
  an outage.
- **Prompt contract** (`CopilotPrompts.System`): four layers in every
  substantive answer (Observed / Derived / Interpretation /
  Recommendation), never an inference as fact, deterministic outputs
  explained never recomputed, user memory canonical, concise human
  voice, tools never named. Prompts live in `PromptRegistry` with ids
  and versions; every response records the version it used.
- **Resilience**: every model call goes through `ChatCallExecutor`
  (bounded timeout, transient-only retries with backoff, no retry after
  a tool ran, cancellation through from the HTTP request) with a
  per-user `ProviderCircuitBreaker` and an optional fallback model.
  Provider failures are classified (bad key, bad model, quota,
  transient) into distinct messages. Sessions are owner-scoped,
  expiring, and locked per conversation so two sends cannot interleave.
- **Context safety**: untrusted user text is delimited, history is
  sanitized, tool output is budgeted, and mutating tool calls are
  audited with redacted payloads. Answers use the structured
  `AgentAnswer` contract (claims are dropped unless a tool returned the
  cited person), and evidence is derived from the tool calls the answer
  actually made.

The user-facing result looks like this: an answer over the user's own queue,
followed by an expandable list of the exact contacts the agent checked.

![Copilot answer about follow-ups](screenshots/08-copilot-answer.png)

![The evidence behind the answer](screenshots/09-copilot-citations.png)

## Business: why it matters

- **Leverage, not automation.** The Copilot turns "I have 200 contacts"
  into "here are 5 people, exactly why each needs you, and a drafted
  message per person" — then stops. The user reviews, edits, approves,
  and logs the real conversation. Every minute of AI work removes busy
  work; no minute removes judgment.
- **Trust as a feature.** Citations on every claim, evidence drawers,
  source excerpts, confirmation gates, audit trails, and honest "nobody
  matches" / "I don't support that schedule" answers. Trust compounds:
  each verified answer makes the next proposal easier to accept.
- **Answers the questions people actually ask.** "Who works at
  Proceedit?" → 15 cited names. "Which contacts there did I call since
  last week?" → filtered from the real log. "What is going on with
  [typo'd name]?" → spelling-variant resolution before any absence
  claim. "Remind me about Mohamed every 10 days" → proposal, confirm,
  persisted with audit.
- **Segments served**: owners protect key relationships before they
  cool; recruiters run talent pipelines with evidence-backed outreach;
  researchers get a citable, deterministic substrate under the
  assistant's prose (see [for-researchers](for-researchers.md)).
