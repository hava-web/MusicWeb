import { useState, type FormEvent } from 'react'
import { postResetPassword } from '../auth/api'
import { Link } from '../app/router'

export function ResetPasswordPage() {
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState(false)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    const token = new URLSearchParams(window.location.search).get('token') ?? ''
    const result = await postResetPassword(token, password)
    setBusy(false)
    if (result.ok) setDone(true)
    else setError(result.message)
  }

  return (
    <div className="auth-card">
      <h1>Đặt lại mật khẩu</h1>
      {done ? (
        <p role="status" className="msg msg--ok">Mật khẩu đã được đặt lại. Bạn có thể đăng nhập.</p>
      ) : (
        <form onSubmit={(e) => void submit(e)}>
          {error && <p role="alert" className="msg msg--error">{error}</p>}
          <label className="field">Mật khẩu mới
            <input type="password" autoComplete="new-password" required minLength={8} value={password} onChange={(e) => setPassword(e.target.value)} />
          </label>
          <button className="btn btn--primary" type="submit" disabled={busy}>Đặt lại mật khẩu</button>
        </form>
      )}
      <div className="auth-links"><Link href="/login">Đăng nhập</Link></div>
    </div>
  )
}
