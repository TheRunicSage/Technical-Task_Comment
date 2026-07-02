import { useCallback, useEffect, useRef, useState } from 'react'
import { addComment, fetchComments, openCommentsStream, type CommentDto } from '../api'
import { playDing } from '../sound'
import { getCurrentUser, setCurrentUser, type CurrentUser } from '../user'
import CommentForm from './CommentForm'
import CommentItem from './CommentItem'
import UserBar from './UserBar'

export default function CommentSection() {
  const [user, setUser] = useState<CurrentUser | null>(() => getCurrentUser())
  const [comments, setComments] = useState<CommentDto[]>([])
  const [serverOffset, setServerOffset] = useState(0)
  const [status, setStatus] = useState<'loading' | 'ready' | 'error'>('loading')
  const [toast, setToast] = useState<string | null>(null)
  const knownIdsRef = useRef<Set<string> | null>(null)
  const loadSeqRef = useRef(0)

  const load = useCallback(async () => {
    const seq = ++loadSeqRef.current
    try {
      const res = await fetchComments(getCurrentUser()?.token)
      // a newer load finished first — this response is stale, drop it
      if (seq !== loadSeqRef.current) return
      setComments(res.comments)
      // countdowns run on the server's clock, not the visitor's — remember the gap
      setServerOffset(Date.parse(res.serverNowUtc) - Date.now())
      setStatus('ready')

      // anything we haven't seen before that isn't ours gets announced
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

  useEffect(() => {
    load()
  }, [load, user])

  useEffect(() => {
    let source: EventSource | null = null
    let retryTimer: number | undefined
    let lastEvent = Date.now()
    let disposed = false

    const connect = () => {
      if (disposed) return
      window.clearTimeout(retryTimer)
      source?.close()
      lastEvent = Date.now()
      source = openCommentsStream()
      // refetch on every (re)connect — catches posts missed while offline, and on
      // first open closes the gap between the mount fetch and the subscription
      source.addEventListener('open', () => {
        lastEvent = Date.now()
        void load()
      })
      source.addEventListener('changed', () => {
        lastEvent = Date.now()
        void load()
      })
      source.addEventListener('ping', () => {
        lastEvent = Date.now()
      })
      source.addEventListener('error', () => {
        // the browser retries CONNECTING errors itself, but a proxy error page
        // closes the stream for good — resurrect it ourselves
        if (source?.readyState === EventSource.CLOSED) {
          retryTimer = window.setTimeout(connect, 3000)
        }
      })
    }
    connect()

    // a dead backend behind a proxy can leave the stream silently open with no
    // error event at all — if pings stop arriving, the connection is a zombie
    const watchdog = window.setInterval(() => {
      if (Date.now() - lastEvent > 35000) connect()
    }, 5000)

    return () => {
      disposed = true
      window.clearTimeout(retryTimer)
      window.clearInterval(watchdog)
      source?.close()
    }
  }, [load])

  useEffect(() => {
    if (!toast) return
    const id = window.setTimeout(() => setToast(null), 4000)
    return () => window.clearTimeout(id)
  }, [toast])

  const count = comments.reduce(
    (n, c) => n + (c.isDeleted ? 0 : 1) + (c.replies?.filter((r) => !r.isDeleted).length ?? 0),
    0,
  )

  return (
    <section className="comments">
      <h2>Comments{status === 'ready' ? ` (${count})` : ''}</h2>
      <UserBar user={user} onChange={(name) => setUser(setCurrentUser(name))} />
      {user && (
        <CommentForm
          submitLabel="Post comment"
          placeholder="Join the discussion…"
          onSubmit={async (content) => {
            await addComment(user.token, user.name, content)
            await load()
          }}
        />
      )}
      {status === 'loading' && <p className="comments-status">Loading comments…</p>}
      {status === 'error' && (
        <p className="comments-status comments-error">
          Could not load comments. Is the API running on port 5080?
        </p>
      )}
      {status === 'ready' && comments.length === 0 && (
        <p className="comments-status">No comments yet — start the conversation.</p>
      )}
      {comments.map((c) => (
        <CommentItem key={c.id} comment={c} user={user} serverOffset={serverOffset} onChanged={load} />
      ))}
      {toast && (
        <div className="toast" role="status" onClick={() => setToast(null)}>
          {toast}
        </div>
      )}
    </section>
  )
}
