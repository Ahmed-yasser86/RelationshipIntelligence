# Relationship Intelligence — who needs you this week, and why

> Every contact list stores people. None of them watch how relationships
> move over time and tap you on the shoulder before drift becomes loss.

![Tests](https://img.shields.io/badge/tests-542_passing-green)
![Backend](https://img.shields.io/badge/backend-NET_9-blue)
![Frontend](https://img.shields.io/badge/frontend-React_TS-blue)
![Database](https://img.shields.io/badge/database-SQL_Server-blue)
![Status](https://img.shields.io/badge/status-working_system-blue)

Relationship Intelligence scores every relationship deterministically
from logged contact history, surfaces who needs attention with the
reason attached, and lets an agentic Copilot answer questions over your
data with citations. It proposes; you decide. Approval is the only path
from AI suggestion to trusted state — nothing sends, nothing records
contact, nothing becomes truth without you.

## The problem: relationships decay silently

Nobody notices a contact going cold until the moment they need them —
the introduction, the referral, the hire — and by then the cost is
already paid. People run networks on guilt and memory ("I should
probably reach out…") with no evidence behind it. The methodological
problem is prior to any feature: **before asking what to do about a
relationship, establish what the record actually shows — what was
logged, what the model derived, and what you yourself asked for — and
keep those three strictly separated.**

## What the system does

Given your logged contact history, it scores every relationship with an
exponential tie-decay model, measures each contact's own rhythm, ranks
an attention queue with per-row reasons ("quiet 120d vs ~30d rhythm"),
enriches it with upcoming events and open commitments, and lets you
express intent in human terms ("stay in touch every 10 days") that
constrains surfacing without touching scores. Paste any text and the AI
turns it into reviewable proposals. Ask the Copilot anything — it calls
read-only tools over your data and cites what it used. Approve drafts,
batches, and findings one by one; nothing acts externally, ever.

## Core framework: three layers that never mix

- **User intention** — cadence, reminders, importance, suggestion
  opt-outs. What you *want*. Never fabricates contact.
- **System-derived state** — urgency, silence, bands, rhythm, network
  flags. What the *data says*. Computed deterministically, explained
  always.
- **Actual interaction** — logged calls, emails, meetings, messages.
  What *happened*. The only thing that moves relationship state.

```mermaid
flowchart LR
    I[Intention:\nyour settings] -.->|constrain surfacing| S[State:\ndeterministic scores]
    L[Interaction:\nlogged contact] --> S
    S --> Q[Queue → Digest → Outreach]
    Q --> C[Copilot answers\nwith tools]
    C -.->|never writes silently| S
```

Details: [methodology](docs/methodology.md).

## What you get

Not features — the outputs the system produces, each with provenance:

- A ranked attention queue where every row carries its reason, evidence
  grade, and rhythm source ("You asked for…" vs "Usual rhythm")
- A weekly digest with signed one-click action links and delivery dedup
- Outreach batches: signal-built member lists with reasons, per-person
  grounded drafts, approval that contacts nobody
- Meetings where planned context never becomes evidence; confirmation
  writes real interactions plus derived memory
- A Things-I-Found review queue: pasted text → findings → conflicts →
  your approval → trusted state with source excerpts
- Per-person preferences and reminders with audit history, global
  defaults with precedence, and a state machine that never fakes contact
- A Copilot that lists all 15 members of an org with citations, filters
  contacts by any combination, tolerates typos via suggestions, and
  proposes before mutating — confirmation-gated, always

## Visual showcase

Every image is a real capture from the running app against the local seeded
database — no mock charts, placeholder people, or fabricated answers. Long
screens are split into several shots. The complete catalogue is in
[docs/screenshots](docs/screenshots/README.md), or browse every image in one
scroll in the [full gallery](docs/screenshots/GALLERY.md).

| | |
|---|---|
| ![Today](docs/screenshots/02-overview-top.png) | ![Attention queue](docs/screenshots/04-attention-queue.png) |
| Today — briefing, attention, follow-ups | Attention — ranked reasons, not bare scores |

| | |
|---|---|
| ![Explain drawer](docs/screenshots/05-attention-explain-drawer.png) | ![Person dossier](docs/screenshots/12-person-story.png) |
| Explain — observed facts vs derived measures | Person — the story so far, with provenance |

| | |
|---|---|
| ![Network map](docs/screenshots/15-network-map.png) | ![Outreach drafts](docs/screenshots/22-outreach-drafts.png) |
| Network — shared context, never observed contact | Outreach — grounded drafts, approval contacts nobody |

| | |
|---|---|
| ![Copilot answer](docs/screenshots/08-copilot-answer.png) | ![Copilot evidence](docs/screenshots/09-copilot-citations.png) |
| Copilot — a real answer | Copilot — the evidence it used |

| | |
|---|---|
| ![Review queue](docs/screenshots/24-found-findings.png) | ![Weekly digest](docs/screenshots/25-digest.png) |
| Things I Found — proposals wait for approval | Digest — preview before anything sends |

## Methodology at a glance

**Tie strength as decayed history.** Each event boosts 1.0, decaying
with a 60-day half-life; equal weights, no hidden tuning.

**Rhythm as measured median.** ≥3 gaps blend median with persona prior
(3 pseudo-observations, clamped 3–180d); fewer gaps show the prior
labeled estimated, bands capped at Drifting.

**Urgency as deficit.** `100·(1 − strength/your-max)` — a ranking aid
over your own history, never a probability or verdict.

**Reminders as intent.** A derived state machine (Disabled/Idle/Due/
Snoozed/Skipped/Completed) where completion happens only through a
real logged interaction.

Details: [methodology](docs/methodology.md) · [pipelines](docs/pipelines.md).

## User experience

Today → Attention → Things I Found → People → Organizations →
Meetings → Outreach → Network → Digest, with the Copilot drawer
everywhere. Full screen-by-screen tour with the AI's role on each:
[user-experience](docs/user-experience.md).

## Technical architecture: Clean Architecture + SOLID

**Core** (`RelationshipIntelligence.Core`, references nothing) —
`Domain/Entities` (Person, Interaction, RelationshipState, memory,
event, meeting, outreach, ingestion, preference entities — 31 tables),
`Services` (scoring, interactions, memory, events, meetings, outreach,
digest, ingestion, preferences, search, orgs — one class per file,
behind `ServiceContracts` + `RepositryContracts` interfaces), `DTOs`
(wire shapes per area).

**AI** (`RelationshipIntelligence.AI`, references Core only) —
`CopilotAgent` (classify → route → tool-call loop) with
`CopilotRouter`, `CopilotPersonResolver`, `CopilotConversationalFlow`,
and `CopilotOutreachFlow`; 12 read-capability classes (37 tools:
contacts, interactions, orgs, events, meetings, outreach, memories,
queue, digest, reminders, preferences, network), `PlanningPlugin`
(6: briefs, batches, drafts, plans), `ActionPlugin` (13
confirmation-gated writes), `CopilotService` (legacy single-shot Q&A
kept for briefing/plan/draft helpers), `IngestionExtractor` +
`MeetingExtractor` (LLM → strict contract), `KernelFactory`,
`AgentSessionStore` (expiring, owner-scoped), `PromptRegistry`,
`ChatCallExecutor` + `ProviderCircuitBreaker`, `PersonNameExtractor`
(typo-tolerant similarity), `PreferenceScheduleParser` (natural
language → supported days).

**Infrastructure** (`RelationshipIntelligence.Infrastructure`) — EF
Core `AppDBContext` (31 `DbSet`s, per-user global query filters on
every user table), one repository class per contract (`Repositries/`),
28 migrations. SQL Server (`Contect_Manager`); seeds (1 user, 10
persons + lookups, 11-contact demo workspace).

**Api** (`RelationshipIntelligence.Api`, the composition root) — 10
controllers (`Account`, `Contacts`, `Copilot`, `Digest`, `Ingestion`,
`Meeting`, `Network`, `Outreach`, `Preference`, + `CustomWebController`
base with global auth filter), JWT Bearer (lowercase `jwt:` keys),
person/meeting ownership filters, CORS, `RelationshipMaintenanceJob`
(nightly recompute). All DI wiring lives in `Program.cs`.

**Client** (`relationship-intelligence-client/src`) — `pages/` (17:
Overview, Queue, Found, People, PersonNew/Detail/Edit, Organizations,
Meetings/Detail, Outreach/Detail, Network, Digest, Login, Register,
DemoLogin), `components/` (attention-row, explain-drawer, briefing-block,
preference-card, ingest-dialog, copilot-drawer, …), `lib/` (`api.ts`
token `ri.token` + 401 handling, `auth.tsx`, `copilot.tsx`,
`ingestion.ts`, `format.ts` canonical silence mirror, `types.ts`
camelCase wire shapes). React 19 + TypeScript + Vite + Tailwind;
`VITE_API_URL` defaults to `http://localhost:5156`.

**Tests** (542 total: 516 + 26) — `RelationshipIntelligence.Tests`
(53 files) and `RelationshipIntelligence.ControllerTests` (5 files),
one class per area: scoring math, preferences/reminders, ingestion,
meetings, outreach, digest, network, search, Copilot plugins and
golden conversations, ownership isolation, architecture boundaries.

Boundaries enforced by project references plus `ArchitectureTests`.
Design: Repository + Unit of Work for data, Plugin/Tool + Agent loop
for the Copilot, derived state machines for reminders/meetings/batches,
ownership filters + global query filters for isolation. Full SOLID
account + pattern inventory: [architecture](docs/architecture.md) ·
[data](docs/data.md) · [api](docs/api.md).

## Copilot

Classify → route → tool-call loop over owner-scoped services; read
tools answer, confirmation-gated writes propose first, and every answer
cites the exact tool calls behind it. Per-user Gemini/OpenAI-compatible
provider with a circuit breaker and optional fallback model, secrets
server-side; sessions are owner-scoped, expiring, and locked per
conversation. Technical and business account: [copilot](docs/copilot.md).

## Run (local dev, no Docker)

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project RelationshipIntelligence.Api/RelationshipIntelligence.Api.csproj --urls http://localhost:5156 --launch-profile http
npm --prefix relationship-intelligence-client run dev -- --port 5173 --strictPort
dotnet test RelationshipIntelligence.sln
```

Sign in with `testuser@contactsmanager.dev` / `Test123!`. Details:
[development](docs/development.md) · [reproducibility](docs/reproducibility.md).

## SonarCloud quality evidence

Verified three-snapshot history (see [report](docs/sonarqube-quality-improvement-report.md) and [screenshots](docs/sonar-snapshots/)):

| Metric | Historical (2026-06-29) | Delivered pre-fix (2026-11-24) | Post-fix (PR #38) |
|---|---|---|---|
| Bugs | 9 | 16 | **0** |
| Vulnerabilities | 10 | 8 | **0** |
| Quality Gate | Failed | Passed | **Passed, 0 new issues** |
| Reliability rating | C | D | **A** |
| Security rating | E | C | **A** |
| New-code coverage | – | 82.1% | **100%** |

The historical snapshot is the genuine SonarCloud analysis of project `ai-ContactsManager` (revision `bd506797…`); the delivered and post-fix snapshots are from project `RelationshipIntelligence` (revisions `eb5f5da…` and `d4256982…`). No values are estimated.

## Documentation index

| Document | What it covers | For whom |
|---|---|---|
| [Overview](docs/overview.md) | What it is, what it isn't, status | Everyone |
| [Product vision](docs/product-vision.md) | Why it matters, horizons | Owners |
| [User experience](docs/user-experience.md) | Every screen + AI on each | Owners |
| [Methodology](docs/methodology.md) | Equations, parameters, grades | Researchers, devs |
| [Pipelines](docs/pipelines.md) | Stage rules + failure behavior | Devs |
| [Architecture](docs/architecture.md) | Layers, flows, limits | Devs |
| [Copilot](docs/copilot.md) | Agent tech + business value | Owners, devs |
| [Data](docs/data.md) | Tables, isolation, seeds | Devs |
| [API](docs/api.md) | Endpoint reference | Devs |
| [Testing](docs/testing.md) | 542 tests: invariants per area | Devs |
| [Reproducibility](docs/reproducibility.md) | Rebuild the system state | Researchers, devs |
| [HR guide](docs/for-hr-recruiters.md) | Pipelines, outreach at scale | HR/recruiters |
| [Research guide](docs/for-researchers.md) | Citable constructs, limits | Researchers |
| [Development](docs/development.md) | Setup, scripts, conventions | Devs |
| [CI/CD](docs/ci-cd.md) | Pipeline, gates, delivery | Devs, owners |
| [Evidence ledger](docs/documentation-evidence-ledger.md) | Claim → source → status | Researchers |
| [SonarCloud quality history](docs/sonarqube-quality-improvement-report.md) | Verified before/after quality snapshots | Everyone |
| [Screenshots](docs/screenshots/README.md) | Real UI captures of every screen | Everyone |
| [Full image gallery](docs/screenshots/GALLERY.md) | Every screenshot in one scroll | Everyone |
| [Existing methodology](docs/METHODOLOGY.md) | Original method record | Researchers |
| [Architecture decisions](docs/architecture-decisions/) | ADRs 01–07 | Devs |

**Status: working system.**
