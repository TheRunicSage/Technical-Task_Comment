import { useCallback, useEffect, useState } from 'react'
import { addComment, fetchComments, type CommentDto } from '../api'
import { getCurrentUser, setCurrentUser, type CurrentUser } from '../user'
import CommentForm from './CommentForm'
import CommentItem from './CommentItem'
import UserBar from './UserBar'

export default function CommentSection() {
  const [user, setUser] = useState<CurrentUser | null>(() => getCurrentUser())
  const [comments, setComments] = useState<CommentDto[]>([])
  const [serverOffset, setServerOffset] = useState(0)
  const [status, setStatus] = useState<'loading' | 'ready' | 'error'>('loading')

  const load = useCallback(async () => {
    try {
      const res = await fetchComments(getCurrentUser()?.token)
      setComments(res.comments)
      // countdowns run on the server's clock, not the visitor's — remember the gap
      setServerOffset(Date.parse(res.serverNowUtc) - Date.now())
      setStatus('ready')
    } catch {
      setStatus('error')
    }
  }, [])

  useEffect(() => {
    load()
  }, [load, user])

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
    </section>
  )
}
