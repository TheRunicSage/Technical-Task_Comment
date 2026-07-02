import { useState } from 'react'
import { addComment, deleteComment, updateComment, type CommentDto } from '../api'
import { EDIT_WINDOW_MS, formatCountdown, relativeTime, useNow } from '../time'
import type { CurrentUser } from '../user'
import CommentForm from './CommentForm'

interface Props {
  comment: CommentDto
  user: CurrentUser | null
  serverOffset: number
  onChanged(): Promise<void> | void
  thread?: { rootId: string; rootDeleted: boolean }
}

const AVATAR_COLORS = ['#7c5cff', '#0ea5e9', '#10b981', '#f59e0b', '#ef4444', '#d946ef']

function initials(name: string): string {
  const parts = name.split(/\s+/).filter(Boolean)
  return ((parts[0]?.[0] ?? '?') + (parts[1]?.[0] ?? '')).toUpperCase()
}

function avatarColor(name: string): string {
  let hash = 0
  for (const ch of name) hash = (hash * 31 + ch.codePointAt(0)!) >>> 0
  return AVATAR_COLORS[hash % AVATAR_COLORS.length]
}

export default function CommentItem({ comment, user, serverOffset, onChanged, thread }: Props) {
  const [mode, setMode] = useState<'view' | 'edit' | 'reply'>('view')
  const [actionError, setActionError] = useState<string | null>(null)
  // tick every second only while a countdown is actually on screen,
  // once a minute otherwise (relative timestamps don't need more)
  const countdownActive =
    comment.isMine &&
    !comment.isDeleted &&
    Date.parse(comment.createdUtc) + EDIT_WINDOW_MS - (Date.now() + serverOffset) > 0
  const nowMs = useNow(countdownActive ? 1000 : 60000)

  const serverNowMs = nowMs + serverOffset
  const remainingMs = Date.parse(comment.createdUtc) + EDIT_WINDOW_MS - serverNowMs
  const canModify = comment.isMine && !comment.isDeleted && remainingMs > 0
  const canReply = user != null && !comment.isDeleted && !thread?.rootDeleted
  // replying to a reply still lands in the same thread, YouTube-style
  const replyTargetId = thread?.rootId ?? comment.id

  async function remove() {
    if (!user || !window.confirm('Delete this comment?')) return
    setActionError(null)
    try {
      await deleteComment(user.token, comment.id)
    } catch (e) {
      setActionError(e instanceof Error ? e.message : 'Delete failed.')
    } finally {
      await onChanged()
    }
  }

  return (
    <div
      className={`comment${thread ? ' comment-reply' : ''}${
        comment.isDeleted ? ' comment-deleted' : ''
      }`}
    >
      <div className="comment-main">
        <span
          className="avatar"
          style={comment.isDeleted ? undefined : { background: avatarColor(comment.authorName) }}
        >
          {comment.isDeleted ? '×' : initials(comment.authorName)}
        </span>
        <div className="comment-body">
          <p className="comment-meta">
            <strong>{comment.isDeleted ? '[deleted]' : comment.authorName}</strong>
            <span title={comment.createdUtc}>{relativeTime(comment.createdUtc, serverNowMs)}</span>
            {comment.editedUtc && <em className="edited-badge">(edited)</em>}
          </p>
          {mode === 'edit' && user ? (
            <CommentForm
              submitLabel="Save"
              initialContent={comment.content}
              autoFocus
              onSubmit={async (content) => {
                await updateComment(user.token, comment.id, content)
                setMode('view')
                await onChanged()
              }}
              onCancel={() => setMode('view')}
            />
          ) : (
            <p className="comment-content">
              {comment.isDeleted ? 'This comment was deleted by its author.' : comment.content}
            </p>
          )}
          {actionError && <p className="form-error">{actionError}</p>}
          {mode !== 'edit' && (canReply || canModify) && (
            <p className="comment-actions">
              {canReply && (
                <button
                  className="btn-link"
                  onClick={() => setMode(mode === 'reply' ? 'view' : 'reply')}
                >
                  Reply
                </button>
              )}
              {canModify && (
                <>
                  <button className="btn-link" onClick={() => setMode('edit')}>
                    Edit
                  </button>
                  <button className="btn-link btn-danger" onClick={remove}>
                    Delete
                  </button>
                  <span className="countdown" title="Time left to edit or delete">
                    {formatCountdown(remainingMs)} left
                  </span>
                </>
              )}
            </p>
          )}
          {mode === 'reply' && user && (
            <CommentForm
              submitLabel="Post reply"
              placeholder={`Reply to ${comment.authorName}…`}
              autoFocus
              onSubmit={async (content) => {
                await addComment(user.token, user.name, content, replyTargetId)
                setMode('view')
                await onChanged()
              }}
              onCancel={() => setMode('view')}
            />
          )}
        </div>
      </div>
      {comment.replies && comment.replies.length > 0 && (
        <div className="replies">
          {comment.replies.map((r) => (
            <CommentItem
              key={r.id}
              comment={r}
              user={user}
              serverOffset={serverOffset}
              onChanged={onChanged}
              thread={{ rootId: comment.id, rootDeleted: comment.isDeleted }}
            />
          ))}
        </div>
      )}
    </div>
  )
}
