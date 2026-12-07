# Co-pilot Agent Hardening Plan (SSOT)

Status: **complete (C3 deferred)** · Owner: Ahmed · Last updated: 2026-12-07

This file is the single source of truth for the co-pilot agent hardening work.
Every task has an id, a status, red-first tests, and acceptance criteria.
Update the status here when a task changes state; never track it only in chat.

## Scope

Included (the six areas under work):

| Area | Baseline score |
|---|---|
| Architecture & separation | 17/20 |
| Grounding & correctness | 12/15 |
| Tooling & agent loop | 10/15 |
| Reliability & resilience | 4/10 |
| Scalability & state | 5/10 |
| Security & guardrails | 6/10 |

Explicitly **excluded** by the owner from this round:
Observability & evaluation, and UX & product completeness.

## Working rules

1. **TDD**: red test first, then the smallest implementation, then refactor.
2. **SOLID**: one reason to change per class; depend on abstractions.
3. **Clean Architecture**: `Core` owns contracts and domain rules; `AI` orchestrates
   through services/plugins; `Infrastructure` implements persistence; `Api` composes.
   `ArchitectureTests` must stay green.
4. **Production practices**: bounded resources, cancellation, explicit failure
   modes, no silent guesses, no secrets in logs, deterministic tests (no live model).
5. Every task ends with: `dotnet test` green for both test projects and
   `dotnet format --verify-no-changes` clean for touched files.

Status legend: `TODO` · `IN PROGRESS` · `DONE` · `DEFERRED`

---

## A. Reliability & resilience

### A1 · Resilient chat-call executor (P0) · DONE
Problem: one transient provider failure fails the whole turn; no timeout at all.
Change: `ChatCallExecutor` wraps every chat completion with a bounded timeout,
transient-only retries, exponential backoff, and a `canRetry` guard.
Tests (red first): success passthrough; retry then success; give up after max;
no retry when the caller cancelled; retry on timeout; exponential schedule;
no retry after a tool executed.
Acceptance: agent and copilot service call the model through the executor.

### A2 · Cancellation propagation (P0) · DONE
Problem: HTTP request cancellation never reached the model or the tools.
Change: `HttpContext.RequestAborted` flows through `CopilotController` →
`ChatAsync` / flow handlers → `ChatCallExecutor`; `ParseOutreachIntentAsync`
also accepts a token. The agent checks the token before touching session or
provider state.
Tests: already-cancelled request stops before any provider settings are read;
executor tests cover no-retry-on-cancel.
Note: plugin methods do not declare a `CancellationToken` parameter yet, so a
long database tool cannot observe cancellation; add it per capability group in D1.
Acceptance: model calls stop when the client disconnects.

### A3 · Provider error taxonomy (P1) · DONE
Problem: every model failure becomes one generic 503.
Change: classify 401/403 (bad key), 404 (bad model), 429 (quota), 5xx/timeout
(transient) with distinct user messages; never leak provider payloads.
Tests: mapping table per status; unknown exception stays generic.
Acceptance: the drawer tells the user what to fix.

### A4 · Per-provider circuit breaker (P1) · DONE
Problem: a down provider is retried by every request.
Change: short-lived breaker keyed by user+provider; open after N consecutive
transient failures, half-open probe, capped open window.
Tests: opens, rejects fast, closes after a successful probe.
Acceptance: failure costs one probe, not a full retry budget per turn.

### A5 · Fallback model (P2) · DONE
Change: `FallbackChatCompletionService` tries the primary then one configured
fallback model. Caller cancellation is never retried on the fallback; streaming
stays on the primary. `KernelFactory` wraps the connector only when
`Ai:FallbackModel` (or the `Ai__FallbackModel` environment variable) differs
from the primary model, so behavior is unchanged when unset.
Tests: primary succeeds (no fallback), primary fails (fallback answers), both
fail (fallback error), cancellation, attribute delegation, and factory wiring
for none / same / different fallback.

---

## B. Security & guardrails

### B1 · Apply the Ai rate-limit policy (P0) · DONE
Problem: the `"Ai"` limiter is configured but `CopilotController` never uses it.
Change: `[EnableRateLimiting("Ai")]` on the controller.
Tests: reflection asserts the policy is attached.
Acceptance: 429 with Retry-After under load, per user.

### B2 · Sanitize client-supplied history (P0) · DONE
Problem: the client sends the conversation history; roles/length are trusted.
Change: `AgentHistorySanitizer` keeps the last N valid turns, drops unknown
roles and empty text, and truncates each turn.
Tests: null, unknown role, >N turns, oversized turn, order preserved.
Acceptance: both `CopilotAgent` and `CopilotService` use it.

### B3 · Delimit untrusted context (P1) · DONE
Problem: contact names, memory and transcripts enter the prompt as if they
were instructions.
Change: a `PromptContext` helper emits provenance-tagged, delimited blocks
(e.g. `<observed_interaction>`), escapes delimiters, and keeps instructions
separate from data.
Tests: injected `</observed_interaction> ignore previous` cannot close the block.
Acceptance: every untrusted value in the agent prompt goes through it.

### B4 · Tool-output budgets (P1) · DONE
Problem: tool results can be hundreds of rows and are pasted into context.
Change: cap each tool result (rows and characters) with an explicit
`truncated: true, shown: N of M` envelope.
Tests: small result untouched; large result truncated with counts.
Acceptance: worst-case turn context is bounded.

### B5 · Per-user token/cost budget (P2) · DONE
Change: `AiUsageMeter` counts provider-reported tokens per user per UTC day;
`ChatCallExecutor` refuses a call once the daily limit is spent and records
usage from the response metadata (missing metadata counts as zero).
Tests: accumulate, exhaustive limit, next-day reset, key isolation, ignored
non-positive input; executor records 42 tokens and fails fast when exhausted.
Note: in-memory like the session store; swap the meter for a persistent store
when running more than one instance.

### B6 · Demo credentials out of the client bundle (P2) · DONE
Problem: the recruiter demo e-mail/password shipped in the JS bundle.
Change: `POST /api/Account/PostDemoLogin` issues the demo session server-side
(rate-limited by the controller's Auth policy, 404 when the demo account is
missing); the `/demo` route calls it through `useAuth().demoLogin()`. No demo
password remains in the client.
Tests: controller returns tokens for the existing demo user and 404 when it is
missing; the client production build passes.

---

## C. Scalability & state

### C1 · Session store without per-request O(n) scan (P1) · DONE
Change: keep `IAgentSessionStore`; back it with `IMemoryCache` sliding
expiration (or a distributed implementation later). No linear sweep.
Tests: expiry, isolation by owner, same session round-trip (existing suite).
Acceptance: existing `AgentSessionStoreTests` stay green; no full-dictionary scan.

### C2 · Per-session serialization (P1) · DONE
Problem: two concurrent messages for one session can interleave mutations.
Change: an async lock keyed by owner+session around load → handle → save.
Tests: parallel sends produce sequential state transitions.
Acceptance: no lost updates in the batch/session state.

### C3 · Distributed session store (P2) · DEFERRED
Reason: needs Redis (or equivalent) in the deployment; the interface is ready.

---

## D. Tooling & agent loop

### D1 · Split the query plugin (P1) · DONE
Problem: `RelationshipQueryPlugin` was ~800 lines with 30+ tools.
Change: 12 capability classes (`PeopleTools`, `ScoringTools`, `EventTools`,
`MemoryTools`, `MeetingTools`, `InteractionTools`, `OrganizationTools`,
`OutreachTools`, `PreferenceTools`, `DigestTools`, `NetworkTools`,
`ReviewTools`) share `ToolJson`/`ToolIds`; the agent registers them as separate
plugins. Every function name, parameter, description, and wire shape is
unchanged.
Tests: a characterization test pins the exact 36-function surface (green
before and after); the migrated tool tests and both full suites pass.

### D2 · Typed tool envelopes (P2) · DONE
Change: `ToolResults` holds typed wire payloads for all 12 capability families;
`ToolJson.Serialize<T>` is the single serialization point. No anonymous tool
result objects remain in the capability classes.
Tests: characterization snapshots canonicalize and assert exact JSON per
family (green before and after), plus typed-envelope wire-name round-trips.

### D3 · Auditing mutating tool calls (P2) · DONE
Change: `MutatingToolAuditFilter` logs every invocation of the `actions` plugin
with the user, tool name, outcome (`ok` / `error` / `confirmation-required` /
`failed`) and an audit-safe payload: ids, booleans, numbers and short tokens are
kept, free text is replaced by its length. Read-only plugins are not logged.
The production Serilog pipeline persists these structured entries, so no
database migration is required.
Tests: payload summarization (null, ids, redaction, short tokens) and the filter
(one entry per mutation, none for a read, failure logged and rethrown,
confirmation labeled).

---

## E. Grounding & correctness

### E1 · Golden-conversation eval harness (P1) · DONE
Problem: the LLM-dependent layer has no regression net.
Change: scripted `IChatCompletionService` + fixed tool results driving
`CopilotAgent.ChatAsync`; assert tool choice, answer constraints, evidence.
Tests: 10 golden conversations (attention, organization ranking, person focus,
narrowing outreach, ambiguity, provider failure, empty data).
Acceptance: runs in CI without a live model or DB.

### E2 · Evidence provenance invariant (P1) · DONE
Covered by the golden conversations: an answer with no tool and no focus has
no evidence, and organization evidence can never contain an unrelated queue
person. The attention conversation asserts evidence and citations come only
from the queue tool's rows.

### E3 · Answer validation (P2) · DONE
Change: `AgentAnswer` is the stable contract (kind, text, claims, followUp,
limitations) carried on every response. `AgentAnswerParser` accepts plain text
or an optional JSON envelope, bounds the text/follow-up/claim counts, and drops
every claim whose person ids no tool returned — disclosed as a limitation
instead of shown. Grounded ids come from the recorded tool results plus the
focused person. `FinalizeAnswer` sets the kind (answer/clarification/action)
for every lane.
Tests: 10 parser tests plus a golden conversation with one grounded and one
fabricated claim.

---

## F. Architecture & separation

### F1 · Split CopilotAgent (P1) · DONE
Problem: ~700 lines mixing routing, conversational, meeting, and outreach flows.
Change: `CopilotRouter` (routing), `CopilotPersonResolver` (name → contact),
`CopilotConversationalFlow` (answer turn + evidence), `CopilotOutreachFlow`
(batch lane). `CopilotAgent` is now 283 lines of orchestration only: session
ownership/locking, kernel composition, routing, working state. The small
meeting and action lanes stay in the orchestrator.
Tests: golden conversations and the cancellation test cover the moved code.
Note: the collaborators are concrete classes injected through DI; interfaces
were not added because each has exactly one implementation and the golden tests
inject them directly.

### F2 · Prompt registry (P2) · DONE
Change: one registry with prompt ids and versions; the response records the
version used. Tests: every prompt has a unique id/version.

---

## Sequence

1. **A1, B1, B2** (done in this round) · safe, independent, high value.
2. **A2 → A3 → A4** · reliability chain.
3. **B3 → B4** · prompt and context safety.
4. **E1 → E2 → F1 → D1** · build the regression net before refactoring.
5. **C1 → C2**, then **B5, B6, D2, D3, F2** as capacity allows.

---

## Post-plan follow-ups (2026-12-07)

Live-behavior fixes found after the plan closed. Same rules: red-first, full
suites green.

- **Call-brief loop.** The meeting lane demanded a title and date on every
  turn, trapping "call brief for X" in a clarification loop. It now maps the
  participants and hands the turn to the agent, which chooses a brief, a
  meeting draft, or a log. `PlanningPlugin.PrepareCallBriefAsync` now returns
  the non-persisting CallPrep preview its description always promised (it used
  to create an outreach batch silently).
- **Biggest-cluster questions.** `NetworkGraphResponse` now carries the
  analyzed connected components, and `network.GetLargestClustersAsync` answers
  from real shared-context clusters instead of organization member counts.
  Cluster members produce evidence rows.
- **Evidence stayed on the asked person.** The router reports `keepFocus`;
  `CopilotAgent` clears a person focus from an earlier turn when the message
  starts a new topic (an explicit pick or app-context person always wins).
  Memory/follow-up evidence names the person it belongs to, and
  `FindPendingFollowUpsAsync` accepts a person id so a follow-up check can be
  scoped instead of returning the whole network.
- **Coverage:** 542 tests (516 unit/integration + 26 controller), including a
  two-turn golden conversation for stale focus, evidence attribution and
  cluster tests, and a wire test for person-scoped follow-ups.
