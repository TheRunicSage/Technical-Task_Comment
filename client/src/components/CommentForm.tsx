import { useState } from 'react'
import { ApiError } from '../api'

// brief says "under 1000 characters" — so 999 is the cap
const MAX = 999

interface Props {
  submitLabel: string
  placeholder?: string
  initialContent?: string
  autoFocus?: boolean
  onSubmit(content: string): Promise<void>
  onCancel?(): void
}

export default function CommentForm({
  submitLabel,
  placeholder,
  initialContent = '',
  autoFocus,
  onSubmit,
  onCancel,
}: Props) {
  const [content, setContent] = useState(initialContent)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const trimmed = content.trim()

  async function submit() {
    setBusy(true)
    setError(null)
    try {
      await onSubmit(trimmed)
      setContent('')
    } catch (e) {
      setError(e instanceof ApiError ? e.message : 'Something went wrong. Please try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <form
      className="comment-form"
      onSubmit={(e) => {
        e.preventDefault()
        if (trimmed && !busy) submit()
      }}
    >
      <textarea
        value={content}
        rows={3}
        maxLength={MAX}
        placeholder={placeholder}
        autoFocus={autoFocus}
        onChange={(e) => setContent(e.target.value)}
      />
      <div className="comment-form-footer">
        <span className={`char-counter${content.length >= MAX * 0.9 ? ' char-counter-warn' : ''}`}>
          {content.length}/{MAX}
        </span>
        {error && <span className="form-error">{error}</span>}
        <span className="form-actions">
          {onCancel && (
            <button type="button" className="btn-ghost" onClick={onCancel} disabled={busy}>
              Cancel
            </button>
          )}
          <button type="submit" disabled={!trimmed || busy}>
            {busy ? '…' : submitLabel}
          </button>
        </span>
      </div>
    </form>
  )
}
