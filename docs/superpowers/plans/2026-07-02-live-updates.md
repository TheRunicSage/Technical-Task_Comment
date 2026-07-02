# Live Updates (SSE) + Toast Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Comments from other users appear without refresh, announced by a toast and a soft synthesized ding.

**Architecture:** In-memory broadcaster (`CommentsChanged`) publishes a tick on every mutation; `GET /api/comments/stream` turns ticks into `text/event-stream` `changed` events (manual write loop — full control over the 15 s heartbeat, no new-API risk); the client's `EventSource` triggers the existing `load()`, which diffs comment ids to decide on a toast + ding. Spec: `docs/superpowers/specs/2026-07-02-live-updates-design.md`.

**Tech Stack:** System.Threading.Channels (built-in), browser-native EventSource, Web Audio API. No new packages on either side.

## Global Constraints

- **This machine only:** every PowerShell session running `dotnet` first needs `$env:Path = "$env:LocalAppData\Microsoft\dotnet;$env:Path"`
- Events carry no payload — they mean "refetch"; `GET /api/comments` stays the single data path.
- Toast + sound ONLY for others' new comments (`isMine === false`), never on first load; edits/deletes sync silently.
- No new dependencies. No audio assets — the ding is synthesized.
- Commits: `git commit -m "<type>: <subject>" -m "Co-Authored-By: Claude <noreply@anthropic.com>"` from repo root.

---

### Task 1: Broadcaster (TDD)

**Files:**
- Create: `server/CommentsApi/CommentsChanged.cs`
- Test: `server/CommentsApi.Tests/CommentsChangedTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `CommentsChanged` with `(ChannelReader<long> Reader, IDisposable Subscription) Subscribe()` and `void Publish()` — used by Task 2. Bounded(1)/DropOldest per subscriber so bursts coalesce into one refetch.

- [ ] **Step 1: Write the failing tests** — `server/CommentsApi.Tests/CommentsChangedTests.cs`:

```csharp
namespace CommentsApi.Tests;

public class CommentsChangedTests
{
    [Fact]
    public void Subscriber_ReceivesPublish()
    {
        var bus = new CommentsChanged();
        var (reader, _) = bus.Subscribe();
        bus.Publish();
        Assert.True(reader.TryRead(out _));
    }

    [Fact]
    public void DisposedSubscriber_DoesNotReceive()
    {
        var bus = new CommentsChanged();
        var (reader, subscription) = bus.Subscribe();
        subscription.Dispose();
        bus.Publish();
        Assert.False(reader.TryRead(out _));
    }

    [Fact]
    public void MultipleSubscribers_AllReceive()
    {
        var bus = new CommentsChanged();
        var (readerA, _) = bus.Subscribe();
        var (readerB, _) = bus.Subscribe();
        bus.Publish();
        Assert.True(readerA.TryRead(out _));
        Assert.True(readerB.TryRead(out _));
    }

    [Fact]
    public void BurstOfPublishes_CoalescesToOneTick()
    {
        var bus = new CommentsChanged();
        var (reader, _) = bus.Subscribe();
        bus.Publish();
        bus.Publish();
        bus.Publish();
        Assert.True(reader.TryRead(out _));
        Assert.False(reader.TryRead(out _));
    }
}
```

- [ ] **Step 2: Run to verify red**

Run (in `server/`): `dotnet test`
Expected: compile error CS0246 — `CommentsChanged` does not exist.

- [ ] **Step 3: Implement** — `server/CommentsApi/CommentsChanged.cs`:

```csharp
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace CommentsApi;

// One channel per connected stream. Capacity 1 with DropOldest means a burst of
// mutations collapses into a single "go refetch" tick per subscriber.
public class CommentsChanged
{
    private readonly ConcurrentDictionary<Guid, Channel<long>> _subscribers = new();

    public (ChannelReader<long> Reader, IDisposable Subscription) Subscribe()
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<long>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
        });
        _subscribers[id] = channel;
        return (channel.Reader, new Subscription(this, id));
    }

    public void Publish()
    {
        foreach (var channel in _subscribers.Values)
            channel.Writer.TryWrite(1);
    }

    private sealed class Subscription(CommentsChanged owner, Guid id) : IDisposable
    {
        public void Dispose() => owner._subscribers.TryRemove(id, out _);
    }
}
```

- [ ] **Step 4: Run to verify green**

Run (in `server/`): `dotnet test`
Expected: PASS — 44 tests (40 existing + 4 new), 0 failures.

- [ ] **Step 5: Commit**

```bash
git add server
git commit -m "feat: comments-changed broadcaster" -m "Co-Authored-By: Claude <noreply@anthropic.com>"
```

---

### Task 2: SSE endpoint + publish hooks

**Files:**
- Modify: `server/CommentsApi/CommentEndpoints.cs` (route, handler, `CommentsChanged` params + `Publish()` calls)
- Modify: `server/CommentsApi/Program.cs` (register singleton)
- Modify: `server/CommentsApi.Tests/CommentsApiTests.cs` (append stream test)

**Interfaces:**
- Consumes: `CommentsChanged.Subscribe()/Publish()` (Task 1)
- Produces: `GET /api/comments/stream` — `text/event-stream`; `: connected` on open, `event: changed\ndata: 1` per publish, `: keep-alive` every 15 s. Task 3's EventSource listens for event name `changed`.

- [ ] **Step 1: Append the failing integration test** to `CommentsApiTests.cs` (inside the class):

```csharp
    [Fact]
    public async Task Stream_EmitsChangedEventWhenCommentPosted()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/comments/stream");
        var res = await _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal("text/event-stream", res.Content.Headers.ContentType!.MediaType);

        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(cts.Token));
        await Post("Alice", "trigger the stream", Alice);

        var sawChanged = false;
        while (await reader.ReadLineAsync(cts.Token) is string line)
        {
            if (line == "event: changed") { sawChanged = true; break; }
        }
        Assert.True(sawChanged);
    }
```

If this proves flaky under TestServer (hangs despite the 10 s guard), delete it per the spec's fallback and note the removal in the commit message — the broadcaster unit tests + live browser verification cover the behavior.

- [ ] **Step 2: Run to verify red**

Run (in `server/`): `dotnet test --filter Stream_EmitsChangedEventWhenCommentPosted`
Expected: FAIL — 404, endpoint not mapped.

- [ ] **Step 3: Implement.** In `Program.cs` add after the `AddSingleton(TimeProvider.System)` line:

```csharp
builder.Services.AddSingleton<CommentsChanged>();
```

In `CommentEndpoints.cs` add the route inside `MapCommentEndpoints`:

```csharp
        group.MapGet("/stream", StreamChanges);
```

Add the handler (before `ToDto`):

```csharp
    private static async Task StreamChanges(
        HttpResponse response, CommentsChanged changes, CancellationToken ct)
    {
        response.Headers.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        var (reader, subscription) = changes.Subscribe();
        using (subscription)
        {
            try
            {
                await response.WriteAsync(": connected\n\n", ct);
                await response.Body.FlushAsync(ct);
                while (true)
                {
                    var tick = reader.WaitToReadAsync(ct).AsTask();
                    var completed = await Task.WhenAny(tick, Task.Delay(TimeSpan.FromSeconds(15), ct));
                    if (completed == tick && await tick)
                    {
                        reader.TryRead(out _);
                        await response.WriteAsync("event: changed\ndata: 1\n\n", ct);
                    }
                    else
                    {
                        // proxies drop idle connections; a comment line keeps them open
                        await response.WriteAsync(": keep-alive\n\n", ct);
                    }
                    await response.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException)
            {
                // client went away — normal end of stream
            }
        }
    }
```

Add a `CommentsChanged changes` parameter to `AddComment`, `EditComment`, and `DeleteComment`, and call `changes.Publish();` immediately after each `await db.SaveChangesAsync();` (three call sites).

- [ ] **Step 4: Run to verify green**

Run (in `server/`): `dotnet test`
Expected: PASS — 45 tests, 0 failures.

- [ ] **Step 5: Commit**

```bash
git add server
git commit -m "feat: SSE stream endpoint publishing on every mutation" -m "Co-Authored-By: Claude <noreply@anthropic.com>"
```

---

### Task 3: Client — EventSource, toast, ding

**Files:**
- Create: `client/src/sound.ts`
- Modify: `client/src/components/CommentSection.tsx`
- Modify: `client/src/index.css` (toast styles)

**Interfaces:**
- Consumes: `GET /api/comments/stream` (`changed` events, Task 2); existing `load()`, `CommentDto.isMine/isDeleted/authorName`
- Produces: `playDing(): void` from `sound.ts`; `.toast` element rendered by `CommentSection`

- [ ] **Step 1: `client/src/sound.ts`**

```ts
let ctx: AudioContext | null = null

export function playDing(): void {
  try {
    ctx ??= new AudioContext()
    if (ctx.state === 'suspended') void ctx.resume()
    // browsers block audio until the visitor has interacted — the toast still shows
    if (ctx.state !== 'running') return
    const t = ctx.currentTime
    for (const [freq, start] of [
      [880, 0],
      [1320, 0.09],
    ] as const) {
      const osc = ctx.createOscillator()
      const gain = ctx.createGain()
      osc.frequency.value = freq
      gain.gain.setValueAtTime(0.0001, t + start)
      gain.gain.exponentialRampToValueAtTime(0.06, t + start + 0.02)
      gain.gain.exponentialRampToValueAtTime(0.0001, t + start + 0.25)
      osc.connect(gain).connect(ctx.destination)
      osc.start(t + start)
      osc.stop(t + start + 0.3)
    }
  } catch {
    // no audio on this browser — fine
  }
}
```

- [ ] **Step 2: Wire into `CommentSection.tsx`.** Change the react import to include `useRef`, and add the sound import:

```tsx
import { useCallback, useEffect, useRef, useState } from 'react'
import { playDing } from '../sound'
```

Add state + ref after the existing `useState` lines:

```tsx
  const [toast, setToast] = useState<string | null>(null)
  const knownIdsRef = useRef<Set<string> | null>(null)
```

Replace the body of `load` so the diff runs after a successful fetch (full replacement of the `load` callback):

```tsx
  const load = useCallback(async () => {
    try {
      const res = await fetchComments(getCurrentUser()?.token)
      setComments(res.comments)
      // countdowns run on the server's clock, not the visitor's — remember the gap
      setServerOffset(Date.parse(res.serverNowUtc) - Date.now())
      setStatus('ready')

      const all = res.comments.flatMap((c) => [c, ...(c.replies ?? [])])
      const prev = knownIdsRef.current
      knownIdsRef.current = new Set(all.map((c) => c.id))
      if (prev) {
        const newcomers = all.filter((c) => !prev.has(c.id) && !c.isMine && !c.isDeleted)
        if (newcomers.length > 0) {
          setToast(
            newcomers.length === 1
              ? `${newcomers[0].authorName} commented`
              : `${newcomers[0].authorName} and ${newcomers.length - 1} other${
                  newcomers.length > 2 ? 's' : ''
                } commented`,
          )
          playDing()
        }
      }
    } catch {
      setStatus('error')
    }
  }, [])
```

Add two effects after the existing `useEffect`:

```tsx
  useEffect(() => {
    const source = new EventSource('/api/comments/stream')
    source.addEventListener('changed', () => {
      void load()
    })
    return () => source.close()
  }, [load])

  useEffect(() => {
    if (!toast) return
    const id = window.setTimeout(() => setToast(null), 4000)
    return () => window.clearTimeout(id)
  }, [toast])
```

Render the toast just before the closing `</section>` tag:

```tsx
      {toast && (
        <div className="toast" onClick={() => setToast(null)}>
          {toast}
        </div>
      )}
```

- [ ] **Step 3: Toast styles** — append to `client/src/index.css`:

```css
.toast {
  position: fixed;
  bottom: 24px;
  left: 50%;
  transform: translateX(-50%);
  background: var(--text);
  color: var(--card);
  padding: 10px 18px;
  border-radius: 999px;
  font-size: 0.9rem;
  box-shadow: 0 4px 16px rgb(0 0 0 / 0.18);
  cursor: pointer;
  animation: toast-in 0.25s ease-out;
  z-index: 10;
}

@keyframes toast-in {
  from {
    opacity: 0;
    transform: translate(-50%, 8px);
  }

  to {
    opacity: 1;
    transform: translate(-50%, 0);
  }
}
```

- [ ] **Step 4: Typecheck + live verification**

Run (in `client/`): `npx tsc -b` — expect clean.
Start both servers (preview tools). Then:
1. Page open with identity A. POST a comment via raw API with a different token/name → within ~1 s the comment appears WITHOUT refresh, toast "«Name» commented" is in the DOM, disappears after ~4 s.
2. Post from the page's own composer → comment appears, NO toast.
3. Reply via raw API under an existing thread → appears nested, toast shows.
4. Kill the API server → page keeps working (EventSource retries silently); restart → stream resumes.

- [ ] **Step 5: Commit**

```bash
git add client
git commit -m "feat: live comment updates with toast and notification sound" -m "Co-Authored-By: Claude <noreply@anthropic.com>"
```

---

### Task 4: README + gates + push

**Files:**
- Modify: `README.md`

**Interfaces:**
- Consumes: decision table + feature list already in README
- Produces: updated deliverable doc; pushed `main`

- [ ] **Step 1: README edits** (exact changes):
1. "What's implemented" gains: `- **Live updates** — new comments from others appear without refresh (SSE + EventSource), with a toast and a soft notification ding; own actions stay silent`.
2. Decisions table gains row: `| Live updates | SSE over SignalR | Push here is one-way (mutations already use HTTP); SignalR earns its keep when the client talks back over the socket. In-memory broadcaster = single server (scale-out note below) |`.
3. "What I'd improve" — replace the `- Live updates (SignalR) so other users' comments appear without refresh` line with `- Scale-out for live updates: the SSE broadcaster is in-process; multiple servers need a Redis backplane or SignalR`.
4. AI usage section gains, after the workflow paragraph: `*Post-submission follow-up (added after the 4-hour window, kept honest here): live comment updates via SSE with a toast + synthesized notification sound — the top item from the more-time list, built through the same decision-gate workflow.*`

- [ ] **Step 2: Gates** — one pass on the diff since `5c677b0` (user's standing cadence): security review of the new unauthenticated stream endpoint (read-only, no user input, no data in events — confirm nothing sensitive leaks and DoS surface is acceptable for scope), simplify pass over the new code, code-review subagent over the range. Fix findings, commit.

- [ ] **Step 3: Push**

```bash
git push origin main
```

Verify: push output shows the new commits on `origin/main`.
