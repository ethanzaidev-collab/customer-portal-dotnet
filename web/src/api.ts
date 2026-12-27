import type { SupportView } from './types'

/** The portal said no, or did not answer. The message can be shown as it is. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    message: string,
    readonly field?: string,
    readonly current?: SupportView,
  ) {
    super(message)
  }
}

let onSignedOut = () => {}
export function whenSignedOut(action: () => void) {
  onSignedOut = action
}

interface Extra {
  /** One key per press of a button. Sending again with the same key cannot do it twice. */
  key?: string
  /** The version a change is based on. */
  version?: number
}

export async function api<T>(method: 'GET' | 'POST' | 'DELETE', url: string, body?: unknown, extra: Extra = {}): Promise<T> {
  const headers: Record<string, string> = { 'X-Portal': '1' }
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  if (extra.key) headers['Idempotency-Key'] = extra.key
  if (extra.version !== undefined) headers['If-Match'] = `"${extra.version}"`

  let response: Response
  try {
    response = await fetch(url, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(15_000),
    })
  } catch {
    throw new ApiError(0, 'offline', 'The portal did not answer. Check your connection, then try again. It is safe to send the same thing twice.')
  }

  const text = await response.text()
  let answer: unknown
  try {
    answer = text === '' ? null : JSON.parse(text)
  } catch {
    throw new ApiError(response.status, 'unreadable', 'The portal is not available right now. Try again in a moment.')
  }

  if (response.ok) return answer as T
  if (response.status === 401 && url !== '/api/session') onSignedOut()
  const problem = answer as { code?: string; message?: string; field?: string | null; current?: SupportView } | null
  throw new ApiError(
    response.status,
    problem?.code ?? 'failed',
    problem?.message ?? 'Something went wrong. Try again in a moment.',
    problem?.field ?? undefined,
    problem?.current,
  )
}

/** crypto.randomUUID exists only on https and localhost, so build it from random bytes where it is missing. */
export function newKey(): string {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID()
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  bytes[6] = (bytes[6]! & 0x0f) | 0x40
  bytes[8] = (bytes[8]! & 0x3f) | 0x80
  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('')
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}
