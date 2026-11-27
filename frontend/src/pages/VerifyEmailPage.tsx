import { useEffect, useState } from 'react'
import { ERROR_GENERIC, postVerifyEmail, type Result } from '../auth/api'
import { Link } from '../app/router'

// The token is single-use and StrictMode (dev) runs the effect twice: share one request per token.
const verifications = new Map<string, Promise<Result>>()
function verifyOnce(token: string): Promise<Result> {
  let request = verifications.get(token)
  if (!request) {
    request = postVerifyEmail(token)
    verifications.set(token, request)
  }
  return request
}

type State = { kind: 'working' } | { kind: 'ok' } | { kind: 'error'; message: string }

export function VerifyEmailPage() {
  const [state, setState] = useState<State>({ kind: 'working' })

  useEffect(() => {
    const token = new URLSearchParams(window.location.search).get('token')
    if (!token) {
      setState({ kind: 'error', message: 'Liên kết xác minh không hợp lệ hoặc đã hết hạn.' })
      return
    }
    let cancelled = false
    verifyOnce(token)
      .then((r) => { if (!cancelled) setState(r.ok ? { kind: 'ok' } : { kind: 'error', message: r.message }) })
      .catch(() => { if (!cancelled) setState({ kind: 'error', message: ERROR_GENERIC }) })
    return () => { cancelled = true }
  }, [])

  return (
    <div className="auth-card">
      <h1>Xác minh email</h1>
      {state.kind === 'working' && <p role="status">Đang xác minh...</p>}
      {state.kind === 'ok' && <p role="status" className="msg msg--ok">Email đã được xác minh. Bạn có thể đăng nhập.</p>}
      {state.kind === 'error' && <p role="alert" className="msg msg--error">{state.message}</p>}
      <div className="auth-links"><Link href="/login">Đăng nhập</Link></div>
    </div>
  )
}
