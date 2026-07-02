import { useState } from 'react'
import type { CurrentUser } from '../user'

interface Props {
  user: CurrentUser | null
  onChange(name: string): void
}

export default function UserBar({ user, onChange }: Props) {
  const [editing, setEditing] = useState(false)
  const [name, setName] = useState(user?.name ?? '')
  const trimmed = name.trim()

  if (user && !editing) {
    return (
      <p className="user-bar">
        Commenting as <strong>{user.name}</strong>{' '}
        <button
          className="btn-link"
          onClick={() => {
            setName(user.name)
            setEditing(true)
          }}
        >
          Change
        </button>
      </p>
    )
  }

  return (
    <form
      className="user-bar user-bar-form"
      onSubmit={(e) => {
        e.preventDefault()
        if (!trimmed) return
        onChange(trimmed)
        setEditing(false)
      }}
    >
      <label htmlFor="commenter-name">
        {user ? 'Change name' : 'Enter your name to join the discussion'}
      </label>
      <span>
        <input
          id="commenter-name"
          value={name}
          maxLength={100}
          placeholder="Your name"
          onChange={(e) => setName(e.target.value)}
        />
        <button type="submit" disabled={!trimmed}>
          {user ? 'Save' : 'Start commenting'}
        </button>
        {user && (
          <button type="button" className="btn-ghost" onClick={() => setEditing(false)}>
            Cancel
          </button>
        )}
      </span>
    </form>
  )
}
