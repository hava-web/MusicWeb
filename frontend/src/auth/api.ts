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
  if (init.body !== undefined && !(init.body instanceof FormData) && !headers['Content-Type']) headers['Content-Type'] = 'application/json'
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

export const LOGIN_FAILED = 'Email hoặc mật khẩu không đúng.'
export const REGISTER_NEUTRAL =
  'Không thể đăng ký với email này. Nếu bạn đã có tài khoản, hãy thử đăng nhập.'
export const FORGOT_NEUTRAL = 'Nếu email này có tài khoản, chúng tôi đã gửi liên kết đặt lại mật khẩu.'
export const ERROR_RATE_LIMITED = 'Quá nhiều lần thử. Vui lòng đợi rồi thử lại.'
export const ERROR_INVALID = 'Thông tin chưa hợp lệ. Vui lòng kiểm tra lại.'
export const ERROR_GENERIC = 'Có lỗi xảy ra. Thử lại sau.'

/** Fixed copy by HTTP status. Server response bodies are never shown. */
function errorFor(status: number): string {
  if (status === 429) return ERROR_RATE_LIMITED
  if (status === 400) return ERROR_INVALID
  return ERROR_GENERIC
}

export type Result = { ok: true; message?: string } | { ok: false; message: string }

export async function fetchMe(): Promise<User | null> {
  const res = await apiFetch('/api/auth/me', { ignore401: true })
  if (res.status === 401) return null
  if (!res.ok) throw new Error('me')
  return (await res.json()) as User
}

async function guarded(run: () => Promise<Result>): Promise<Result> {
  try {
    return await run()
  } catch {
    return { ok: false, message: ERROR_GENERIC } // offline, CSRF fetch failure, etc.
  }
}

export const postLogin = (email: string, password: string): Promise<Result> =>
  guarded(async () => {
    const res = await post('/api/auth/login', { email, password })
    resetCsrfToken() // session changed: fetch a token bound to the new session
    if (res.ok) return { ok: true }
    if (res.status === 429 || res.status >= 500) return { ok: false, message: errorFor(res.status) }
    return { ok: false, message: LOGIN_FAILED }
  })

export async function postLogout(): Promise<void> {
  // 401 means the session is already gone: treated as logged out.
  await post('/api/auth/logout', undefined, { ignore401: true }).catch(() => undefined)
  resetCsrfToken()
}

export const postRegister = (email: string, password: string, displayName: string): Promise<Result> =>
  guarded(async () => {
    const res = await post('/api/auth/register', { email, password, displayName })
    return res.status === 202 ? { ok: true, message: REGISTER_NEUTRAL } : { ok: false, message: errorFor(res.status) }
  })

export const postVerifyEmail = (token: string): Promise<Result> =>
  guarded(async () => {
    const res = await post('/api/auth/verify-email', { token })
    return res.ok ? { ok: true } : { ok: false, message: errorFor(res.status) }
  })

export const postForgotPassword = (email: string): Promise<Result> =>
  guarded(async () => {
    const res = await post('/api/auth/forgot-password', { email })
    return res.ok ? { ok: true, message: FORGOT_NEUTRAL } : { ok: false, message: errorFor(res.status) }
  })

export const postResetPassword = (token: string, newPassword: string): Promise<Result> =>
  guarded(async () => {
    const res = await post('/api/auth/reset-password', { token, newPassword })
    return res.ok ? { ok: true } : { ok: false, message: errorFor(res.status) }
  })
