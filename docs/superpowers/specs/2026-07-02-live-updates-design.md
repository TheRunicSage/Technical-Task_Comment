# Design Spec — Live Comment Updates (SSE) + Toast Notification

**Date:** 2026-07-02 · **Status:** post-submission follow-up (outside the 4-hour window, documented as such)

## 1. Goal

Comments posted by other users appear without a manual refresh, announced by a small toast
and a soft notification sound. Own actions stay silent. Edits/deletes sync silently.

## 2. Decisions

| Decision | Choice | Rejected |
|---|---|---|
| Transport | Server-Sent Events (native EventSource, .NET stream endpoint) | SignalR (bidirectional machinery for a one-way need), 5s polling (lag + chatter) |
| Event payload | None — event means "refetch"; `GET /api/comments` stays the single data path | Pushing comment payloads (second serialization path to keep consistent) |
| Sound | Two-note ding synthesized via Web Audio API | Shipping an audio asset |
| Destination | `main`, with a dated post-submission note in the README | Feature branch (user chose main) |

## 3. Server

- `CommentsChanged.cs` — singleton broadcaster. One `Channel<long>` per subscriber in a
  `ConcurrentDictionary<Guid, Channel<long>>`; `Subscribe()` returns the channel + disposal
  that removes it; `Publish()` writes a tick to every subscriber (non-blocking, drop-oldest).
- `GET /api/comments/stream` — `text/event-stream`; emits event `changed` (data irrelevant)
  on every publish, plus a keep-alive comment line every 15 s so idle proxies don't cut the
  connection. Native `TypedResults.ServerSentEvents` if it compiles per docs; otherwise a
  manual write loop on `Response.Body` (same wire format).
- `POST/PUT/DELETE` handlers call `Publish()` immediately after `SaveChangesAsync()`.
- Known limit (documented): in-memory broadcaster ⇒ single server process.

## 4. Client

- `CommentSection`: effect opens `EventSource('/api/comments/stream')`, listens for
  `changed` → existing `load()`; closes on unmount. EventSource auto-reconnects natively.
  Own mutations cause one redundant refetch (own handler + ping) — accepted, cheap GET.
- New-comment detection inside `load()`: keep a ref with the previous fetch's id set
  (top-level + replies). Newcomers = ids not in the set, `isMine === false`. Skip entirely
  on the first load. If newcomers exist → toast + ding.
- Toast: fixed bottom-center card, text "«Name» commented" ("«Name» and N others" when
  several arrive in one refetch), auto-dismiss after 4 s, dismiss on click. Styling matches
  existing cards.
- `sound.ts` — `playDing()`: lazy `AudioContext`, two short sine notes (~880→1320 Hz,
  ~0.15 s, gentle gain envelope). If the context is suspended by autoplay policy after a
  `resume()` attempt, skip silently — the toast still shows.

## 5. Testing

- Unit: broadcaster — subscriber receives publish; disposed subscriber does not; multiple
  subscribers all receive.
- Integration (attempt): open `/api/comments/stream` with `ResponseHeadersRead`, POST a
  comment, assert a `changed` event within 5 s. If flaky under `WebApplicationFactory`,
  drop it in favor of the unit tests + live verification, and say so in the plan.
- Live verification in the browser preview: API-post as a second identity → comment appears
  without refresh, toast visible in DOM; own post produces no toast.

## 6. README updates

Move live updates from "what I'd improve" to "what's implemented"; add the SSE-over-SignalR
decision row; add scale-out note (Redis backplane / SignalR) to the more-time list; dated
note that this feature was added after the 4-hour submission window.
