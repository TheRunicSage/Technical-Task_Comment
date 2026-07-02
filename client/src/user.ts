export interface CurrentUser {
  name: string
  token: string
}

const KEY = 'comments.currentUser'

export function getCurrentUser(): CurrentUser | null {
  const raw = localStorage.getItem(KEY)
  if (!raw) return null
  try {
    return JSON.parse(raw) as CurrentUser
  } catch {
    return null
  }
}

export function setCurrentUser(name: string): CurrentUser {
  const user: CurrentUser = { name, token: getCurrentUser()?.token ?? crypto.randomUUID() }
  localStorage.setItem(KEY, JSON.stringify(user))
  return user
}
