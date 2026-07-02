export interface CurrentUser {
  name: string
  token: string
}

const KEY = 'comments.currentUser'

export function getCurrentUser(): CurrentUser | null {
  const raw = localStorage.getItem(KEY)
  if (!raw) return null
  try {
    const parsed = JSON.parse(raw)
    return typeof parsed?.name === 'string' && typeof parsed?.token === 'string'
      ? (parsed as CurrentUser)
      : null
  } catch {
    return null
  }
}

export function setCurrentUser(name: string): CurrentUser {
  // changing your name keeps the same token, so you still own your older comments
  const user: CurrentUser = { name, token: getCurrentUser()?.token ?? crypto.randomUUID() }
  localStorage.setItem(KEY, JSON.stringify(user))
  return user
}
