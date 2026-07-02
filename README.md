# Blog Comment Section — React + .NET 10 + SQLite

A standalone, embeddable comment section for a blog: threaded comments (one level), guest
identity, and a 5-minute edit/delete window enforced on both client and server.

## Run it locally

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/download), Node 20+.

```bash
# terminal A — API on http://localhost:5080 (SQLite file auto-created on first run)
cd server/CommentsApi
dotnet run

# terminal B — client on http://localhost:5173 (proxies /api to the API)
cd client
npm install
npm run dev
```

Open http://localhost:5173. To test two users, use a second browser or a private window.

```bash
# backend tests (38: domain rules + full API integration suite)
cd server
dotnet test
```

## What's implemented

- **View comments** — `GET /api/comments`, top-level sorted newest-first
- **Add a comment** — name + content; guest identity stored in `localStorage`
- **Reply** — one level of nesting, enforced server-side (replying to a reply attaches to the
  thread root, YouTube-style); replies read oldest-first within a thread
- **Edit/delete own comments within 5 minutes** — server is the source of truth
  (`TimeProvider`-injected clock, tested at the exact 5:00 boundary); client mirrors it with a
  live countdown pinned to *server* time via a clock-offset from `serverNowUtc`
- **Validation** — non-empty and under 1000 chars (999 max — the brief's strict wording; name ≤100), enforced in the form *and* the API
- **No real auth** — "enter your name" flow; a client-generated UUID token accompanies writes
  so only the author's browser can edit/delete their comments
- **Live updates** — new comments from others appear without refresh (SSE + EventSource),
  with a toast and a soft notification ding; own actions stay silent

## Design decisions & tradeoffs

| Decision | Choice | Why / rejected alternatives |
|---|---|---|
| UX exemplar | YouTube/Disqus hybrid | Direct product analog for "embedded blog comments"; HN-minimalist too plain, Reddit collapse machinery unneeded at one level |
| Database | SQLite via EF Core | Clone → run with zero setup; Postgres+Docker adds reviewer friction; provider swap is one line |
| Delete with replies | Soft delete → "[deleted]" placeholder | Reddit pattern; cascade destroys others' content, blocking delete revokes the promised window |
| Ownership | Client UUID token (`X-Author-Token`) | Name-matching is trivially impersonable; server sessions drift toward the real auth the brief excluded. Honest limitation: clearing localStorage orphans your comments |
| `isMine` computed server-side | GET accepts the token and returns a boolean | The token never appears in any response payload; the client stays dumb |
| Edit window anchor | Original post time (edits don't reset it) | Stack Overflow's grace-period behavior; prevents indefinite edit-chaining |
| Schema | `EnsureCreated` on startup | Right-sized for a take-home; EF migrations are the first production upgrade |
| Mutations | Refetch after write, no optimistic UI | Correctness over perceived latency at this scale |
| XSS stance | React's default escaping; content is plain text | No HTML rendering of user input anywhere |
| Timestamps | UTC value converters + `Z`-suffix serialization test | SQLite round-trips `DateTime` as `Kind=Unspecified`; without the converter, browsers would parse timestamps as local time (a classic subtle bug — regression-tested) |
| Live updates | SSE over SignalR | Push here is one-way (mutations already use HTTP); SignalR earns its keep when the client talks back over the socket. Events carry no payload — they mean "refetch", so `GET /api/comments` stays the single data path. In-memory broadcaster = single server (scale-out note below) |

## Exemplar research (done before any code)

| Platform | What was borrowed |
|---|---|
| **Disqus** | The product shape itself: embeddable widget, guest commenting with just a name, newest-first sort |
| **Stack Overflow** | The 5-minute edit grace period — the brief's window is this pattern verbatim — plus the "edited" indicator |
| **YouTube** | One-level reply model: flat, oldest-first replies under a root; reply-to-reply joins the same thread |
| **Reddit** | "[deleted]" placeholder so threads with replies never orphan |
| uxcel / Hongkiat guides | Depth ≤2, name/timestamp typographic hierarchy, char counter near the limit, relative timestamps |

## What I'd improve with more time

- Real auth (the token scheme is ownership, not identity)
- EF Core migrations instead of `EnsureCreated`
- Optimistic updates with rollback, instead of refetch-after-write
- Pagination / "load more" (currently loads all comments)
- Scale-out for live updates: the SSE broadcaster is in-process; multiple servers need a
  Redis backplane or SignalR
- Rate limiting and content moderation hooks
- Frontend component tests (React Testing Library) — backend got the automated budget
- Accessibility pass: focus management when inline composers open, `aria-live` on the list
- Markdown (rendered safely) in comments
- Single-container deployment serving the built client from the API

## AI usage

Built end-to-end with Claude Code, deliberately structured so every judgment call
was mine and the model did the labor between them.

**Workflow:** exemplar research first (web sweep across Disqus/SO/YouTube/Reddit + UX guides)
→ six explicit lettered decision points, each presented with trade-offs and answered by me
before any code existed → a written spec I reviewed and edited before approving → a
step-by-step implementation plan (committed, in `docs/superpowers/`) → test-first execution
with per-task commits → live browser verification of every UI behavior.

**What the AI did:** the research sweep, drafting the spec and plan, generating code and
tests, running the red-green TDD loops, driving a headless browser through the manual
verification checklist.

**What I did:** every decision-point call (UX exemplar, SQLite, soft-delete semantics,
backend-focused test depth, ownership model, docs format); edited the spec's framing before
sign-off; ratified the "edits don't reset the window" behavior it flagged rather than let it
assume; interacted with the running app mid-verification.

**Where the process caught real issues (not vibes):**
- NuGet flagged a high-severity advisory (GHSA-2m69-gcr7-jv3q) on a transitive SQLite native
  package during the first build — pinned the patched bundle before writing any endpoint code.
- A chained shell command committed the API client before its typecheck ran; the check failed
  (`erasableSyntaxOnly` forbids TS constructor parameter properties), so the class was
  rewritten and the broken commit amended before it was ever pushed.
- The SQLite `DateTime Kind=Unspecified` round-trip bug was designed out up front (value
  converters + a serialization regression test asserting the `Z` suffix), not discovered later.
- Live verification caught a cosmetic bug no test covered: replies under a deleted root
  rendered an empty actions row; fixed before commit.
- A four-angle automated review pass (reuse / simplification / efficiency / altitude) before
  push surfaced 10 findings; 8 were applied (e.g. N-comments × 1 Hz timers → need-based
  interval) and 2 rejected with written reasoning — one proposed "optimization" (dropping a
  React effect dependency as a redundant refetch) would have left stale ownership flags after
  an external localStorage reset, so it stayed.
- An independent pre-push code review found the one real spec deviation — `ParentId` had no
  FK constraint, so a delete/reply race could silently orphan rows — plus two untested rule
  branches. Fixed, covered, and re-verified live (orphan insert now returns 400).
- A final re-read of the brief before pushing caught a boundary mis-read: "under 1000
  characters" had drifted to ≤1000 in the spec. Flipped to a strict max of 999 and updated
  the boundary tests to pin it.

**Representative prompts:** the assessment brief itself, plus: *"research on top public apps
that have a forum-style commenting feature and then build by first having exemplars. Don't
take any assumptions and work with me by asking questions"* — that instruction shaped the
whole session. The decision-point answers ("A — SQLite", "A — soft delete placeholder", …)
are recorded in the spec's decision log.

**Full trail:** `docs/superpowers/specs/2026-07-02-comment-feature-design.md` (spec with
decision log) and `docs/superpowers/plans/2026-07-02-comment-section.md` (the executed plan)
are committed exactly as the session produced them.

*Post-submission follow-up (added after the 4-hour window, kept honest here): live comment
updates via SSE with a toast + synthesized notification sound — the top item from the
more-time list, built through the same decision-gate workflow (spec and plan under
`docs/superpowers/`). Verification earned its keep again: the restart drill showed that a
dead backend behind the dev proxy leaves EventSource silently open with no error event, so
the heartbeat became a real `ping` event with a client-side watchdog that rebuilds zombie
connections and refetches on reconnect.*
