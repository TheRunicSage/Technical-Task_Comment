# Design Spec — Embeddable Blog Comment Section

**Date:** 2026-07-02 · **Time box:** 4 hours · **Stack (fixed by brief):** React · C# (.NET) · SQL

## 1. Context

Task: build a standalone commenting feature that could be embedded into a blog
(no blog required). Evaluated on approach and AI-tool workflow as much as on the code.
This spec was produced through exemplar research followed by six explicit decision points,
each resolved by the candidate before any code was written.

## 2. Requirements (from the brief)

- View the list of comments, sorted newest first
- Add a comment (name + content)
- Reply to a comment (one level of nesting)
- Edit or delete own comments within 5 minutes of posting
- 5-minute window enforced on **both** client and server
- Validation: non-empty content, under 1000 characters
- No real auth: "enter your name" flow, current user stored in the browser

## 3. Exemplar research

| Platform | Pattern borrowed |
|---|---|
| **Disqus** | The product analog itself (embedded blog comments); guest commenting with just a name; newest-first sort mode |
| **Stack Overflow** | The 5-minute edit grace period, verbatim; "edited" indicator after edits |
| **YouTube** | One-level nesting model: replies are a flat, oldest-first list under a top-level comment; replying to a reply attaches to the thread root; inline reply composer |
| **Reddit** | "[deleted]" placeholder when a comment with replies is removed, so threads never orphan |
| General UX guidance (uxcel, Hongkiat) | Keep depth ≤2, typographic hierarchy (name > timestamp), character counter near limit, relative timestamps |

## 4. Decision log

| # | Decision | Chosen | Rejected alternatives (why) |
|---|---|---|---|
| D1 | UX exemplar | YouTube/Disqus hybrid: cards, avatar initials, inline reply composer, one-level indent | HN-minimalist (visually plain), Reddit-style (collapse machinery unneeded at one level) |
| D2 | Database | SQLite via EF Core | Postgres+Docker (reviewer friction), SQL Server (Windows-bound/heavy) |
| D3 | Delete with replies | Soft delete → "[deleted]" placeholder, replies kept; hard delete when no replies | Cascade (destroys others' content), block-delete (revokes promised window) |
| D4 | Test depth | Backend-focused: domain unit tests + API integration tests | Full-stack (~1h cost), manual-only (weak depth signal) |
| D5 | AI-usage note | Strategy narrative in README with curated decision points | Full prompt log (noisy), brief note (undersells evaluation criterion) |
| D6 | Ownership | Client-generated UUID token in localStorage, sent as `X-Author-Token` on writes | Name matching (trivially impersonable), server sessions (drifts toward excluded real auth) |

## 5. Architecture

One repo, two apps, run in two terminals:

```
server/   ASP.NET Core minimal API + EF Core + SQLite   → http://localhost:5080
client/   Vite + React + TypeScript                     → http://localhost:5173 (proxies /api)
```

The client ships a demo blog-post page hosting `<CommentSection />` to show the embed context.
No Docker, no auth framework, no state-management library.

## 6. Data model

Single table `Comments`:

| Column | Type | Notes |
|---|---|---|
| `Id` | GUID PK | |
| `ParentId` | GUID FK → Comments, nullable | must reference a **top-level** comment (400 otherwise) |
| `AuthorName` | text, required | trimmed, ≤100 chars (brief silent on name rules; cap is a server necessity) |
| `Content` | text, required | trimmed non-empty, under 1000 chars (999 max — brief's strict wording) |
| `AuthorToken` | GUID | never returned by the API |
| `CreatedUtc` | datetime | set by server clock |
| `EditedUtc` | datetime, nullable | set on successful edit |
| `IsDeleted` | bool | soft-delete flag |

Index: `(ParentId, CreatedUtc)`.

## 7. API contract

Errors use `application/problem+json`. Ownership credential: `X-Author-Token` header on all writes.

| Endpoint | Behavior |
|---|---|
| `GET /api/comments` | `{ serverNowUtc, comments: [ {id, authorName, content, createdUtc, editedUtc, isDeleted, isMine, replies: [...] } ] }`. Top-level newest-first; replies oldest-first. Optional `X-Author-Token` on GET lets the server compute `isMine` per comment (the token itself is never serialized). Deleted comments appear only as placeholders (no name/content). |
| `POST /api/comments` | Body `{ authorName, content, parentId? }`. 201 with created comment; 400 on validation failure or non-top-level `parentId`. |
| `PUT /api/comments/{id}` | Body `{ content }`. 200; 400 invalid; 404 unknown/deleted; 403 `not_owner`; 403 `window_expired`. |
| `DELETE /api/comments/{id}` | Soft-delete if replies exist, hard-delete otherwise. 204; 404; 403 `not_owner` / `window_expired`. |

`serverNowUtc` exists so the client computes countdowns against **server** time (clock-skew safety).

## 8. The 5-minute window

- **Server (source of truth):** checked at mutation time via injected `TimeProvider`
  (`CreatedUtc + 5min >= now`). Constant lives in one place.
- **Client (mirror):** own comments show Edit/Delete with a live countdown ("4:32").
  On fetch the client stores `offset = serverNowUtc − localNow`; remaining time =
  `(createdUtc + 5min) − (localNow + offset)`. Controls vanish at zero.
  If a race slips through, the server 403 is surfaced as a friendly message + list refresh.
- Editing does **not** reset the window (Stack Overflow behavior; window anchors to `CreatedUtc`).

## 9. Validation

| Field | Client | Server |
|---|---|---|
| Content | disabled submit when empty; textarea capped at 999; live counter, amber near limit | trim → non-empty and under 1000 → else 400 |
| Name | required at the name gate; ≤100 | trim → non-empty and ≤100 → else 400 |

## 10. Frontend structure

- `UserBar` — name gate; persists `{ name, token: crypto.randomUUID() }` to localStorage;
  "Commenting as X — change" once set.
- `CommentSection` — fetches, holds state (`useState`/`useReducer`), renders form + list.
- `CommentForm` — three modes: new / reply / edit; counter; inline errors.
- `CommentItem` — avatar initials, name, relative timestamp, "edited" badge, countdown +
  Edit/Delete for own comments, Reply action; renders reply list one level deep;
  "[deleted]" placeholder styling for soft-deleted comments.
- Reply on a reply targets the thread root (YouTube pattern).

## 11. Error handling

- API: problem+json everywhere; distinct error codes `validation`, `not_owner`, `window_expired`.
- Client: inline form errors; non-blocking banner for fetch failures; expired-window race
  → message + refresh.

## 12. Testing plan

- **Domain unit tests (xUnit, faked `TimeProvider`):** window boundary at exactly 5:00,
  just-inside/just-outside, ownership mismatch, validation edges (empty, whitespace-only,
  999 vs 1000 chars), nesting rule (reply-to-reply rejected), soft-vs-hard delete choice.
- **API integration tests (`WebApplicationFactory` + SQLite in-memory):** happy path per
  endpoint, 400/403/404 paths, token never leaked in GET payload.
- Frontend: manual verification checklist; automated UI tests listed under "with more time".

## 13. Out of scope / with more time

Real auth, pagination, live updates (SignalR), rate limiting, markdown/rich text, votes,
moderation, accessibility audit beyond basics, deployment. Each gets a line in the README's
"what I'd improve" section.

## 14. Run plan (README will document)

```
cd server/CommentsApi && dotnet run   # creates the SQLite schema on startup (EnsureCreated; migrations = production upgrade)
cd client && npm install && npm run dev
```
