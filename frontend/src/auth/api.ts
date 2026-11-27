export type User = { id: string; email: string; displayName: string; role: string; authProvider?: string }

const CSRF_HEADER = 'X-XSRF-TOKEN'
// Requests that are not session-bound: a 401 here is a normal answer, not "signed out".
const NOT_SESSION_BOUND = [
  '/api/auth/login',
  '/api/auth/register',
  '/api/auth/verify-email',
  '/api/auth/forgot-password',
  '/api/auth/reset-password',
]

let csrfToken: string | null = null
let onUnauthorized: (() => void) | null = null

export function setUnauthorizedHandler(handler: (() => void) | null) {
  onUnauthorized = handler
}

/** Drop the cached anti-forgery token (call after login and logout). */
export function resetCsrfToken() {
  csrfToken = null
}

async function getCsrfToken(): Promise<string> {
  if (csrfToken) return csrfToken
  const res = await fetch('/api/auth/csrf', { credentials: 'include' })
  if (!res.ok) throw new Error('csrf')
  csrfToken = ((await res.json()) as { token: string }).token
  return csrfToken
}

export type ApiOptions = RequestInit & {
  /** Do not treat 401 as "signed out" (used for the initial /me probe and logout). */
  ignore401?: boolean
}

async function send(path: string, init: RequestInit, write: boolean): Promise<Response> {
  const headers: Record<string, string> = { ...(init.headers as Record<string, string> | undefined) }
  if (init.body !== undefined && !headers['Content-Type']) headers['Content-Type'] = 'application/json'
  if (write) headers[CSRF_HEADER] = await getCsrfToken()
  return fetch(path, { ...init, headers, credentials: 'include' })
}

export async function apiFetch(path: string, options: ApiOptions = {}): Promise<Response> {
  const { ignore401, ...init } = options
  const write = (init.method ?? 'GET').toUpperCase() !== 'GET'
  let res = await send(path, init, write)
  if (write && res.status === 400) {
    resetCsrfToken()
    res = await send(path, init, write) // retry once with a fresh token
  }
  if (res.status === 401 && !ignore401 && !NOT_SESSION_BOUND.includes(path)) onUnauthorized?.()
  return res
}

const post = (path: string, body?: unknown, options: ApiOptions = {}) =>
  apiFetch(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body), ...options })

async function messageOf(res: Response, fallback: string): Promise<string> {
  try {
    const data = (await res.json()) as { message?: string }
    return data.message || fallback
  } catch {
    return fallback
  }
}

export const LOGIN_FAILED = 'Email hoặc mật khẩu không đúng.'
export const REGISTER_NEUTRAL =
  'Không thể đăng ký với email này. Nếu bạn đã có tài khoản, hãy thử đăng nhập.'
const GENERIC_ERROR = 'Đã có lỗi xảy ra. Thử lại sau.'

export type Result = { ok: true; message?: string } | { ok: false; message: string }

export async function fetchMe(): Promise<User | null> {
  const res = await apiFetch('/api/auth/me', { ignore401: true })
  if (res.status === 401) return null
  if (!res.ok) throw new Error('me')
  return (await res.json()) as User
}

export async function postLogin(email: string, password: string): Promise<Result> {
  const res = await post('/api/auth/login', { email, password })
  resetCsrfToken() // session changed: fetch a token bound to the new session
  if (res.ok) return { ok: true }
  if (res.status === 429) return { ok: false, message: await messageOf(res, GENERIC_ERROR) }
  return { ok: false, message: LOGIN_FAILED }
}

export async function postLogout(): Promise<void> {
  // 401 means the session is already gone: treated as logged out.
  await post('/api/auth/logout', undefined, { ignore401: true }).catch(() => undefined)
  resetCsrfToken()
}

export async function postRegister(email: string, password: string, displayName: string): Promise<Result> {
  const res = await post('/api/auth/register', { email, password, displayName })
  if (res.status === 202) return { ok: true, message: REGISTER_NEUTRAL }
  return { ok: false, message: await messageOf(res, GENERIC_ERROR) }
}

export async function postVerifyEmail(token: string): Promise<Result> {
  const res = await post('/api/auth/verify-email', { token })
  return res.ok ? { ok: true } : { ok: false, message: await messageOf(res, GENERIC_ERROR) }
}

export async function postForgotPassword(email: string): Promise<Result> {
  const res = await post('/api/auth/forgot-password', { email })
  return res.ok || res.status === 202
    ? { ok: true, message: await messageOf(res, '') }
    : { ok: false, message: await messageOf(res, GENERIC_ERROR) }
}

export async function postResetPassword(token: string, newPassword: string): Promise<Result> {
  const res = await post('/api/auth/reset-password', { token, newPassword })
  return res.ok ? { ok: true } : { ok: false, message: await messageOf(res, GENERIC_ERROR) }
}
