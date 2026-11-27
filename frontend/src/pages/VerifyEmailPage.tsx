import { useEffect, useState } from 'react'
import { postVerifyEmail } from '../auth/api'
import { Link } from '../app/router'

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
    postVerifyEmail(token)
      .then((r) => { if (!cancelled) setState(r.ok ? { kind: 'ok' } : { kind: 'error', message: r.message }) })
      .catch(() => { if (!cancelled) setState({ kind: 'error', message: 'Đã có lỗi xảy ra. Thử lại sau.' }) })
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
