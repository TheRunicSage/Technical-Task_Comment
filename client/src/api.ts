export interface CommentDto {
  id: string
  authorName: string
  content: string
  createdUtc: string
  editedUtc: string | null
  isDeleted: boolean
  isMine: boolean
  replies: CommentDto[] | null
}

export interface CommentsResponse {
  serverNowUtc: string
  comments: CommentDto[]
}

export class ApiError extends Error {
  status: number
  code: string

  constructor(status: number, code: string, message: string) {
    super(message)
    this.status = status
    this.code = code
  }
}

async function ensureOk(res: Response): Promise<void> {
  if (res.ok) return
  let code = 'unknown'
  let detail = `Request failed (${res.status}).`
  try {
    const body = await res.json()
    if (typeof body.code === 'string') code = body.code
    if (typeof body.detail === 'string') detail = body.detail
  } catch {
    // non-JSON error body; keep defaults
  }
  throw new ApiError(res.status, code, detail)
}

export async function fetchComments(token?: string): Promise<CommentsResponse> {
  const res = await fetch('/api/comments', {
    headers: token ? { 'X-Author-Token': token } : undefined,
  })
  await ensureOk(res)
  return res.json()
}

export async function addComment(
  token: string,
  authorName: string,
  content: string,
  parentId?: string,
): Promise<void> {
  const res = await fetch('/api/comments', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-Author-Token': token },
    body: JSON.stringify({ authorName, content, parentId: parentId ?? null }),
  })
  await ensureOk(res)
}

export async function updateComment(token: string, id: string, content: string): Promise<void> {
  const res = await fetch(`/api/comments/${id}`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json', 'X-Author-Token': token },
    body: JSON.stringify({ content }),
  })
  await ensureOk(res)
}

export async function deleteComment(token: string, id: string): Promise<void> {
  const res = await fetch(`/api/comments/${id}`, {
    method: 'DELETE',
    headers: { 'X-Author-Token': token },
  })
  await ensureOk(res)
}
