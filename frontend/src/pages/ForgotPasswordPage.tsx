import { useState, type FormEvent } from 'react'
import { postForgotPassword } from '../auth/api'
import { Link } from '../app/router'

const NEUTRAL = 'Nếu email này có tài khoản, chúng tôi đã gửi liên kết đặt lại mật khẩu.'

export function ForgotPasswordPage() {
  const [email, setEmail] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    const result = await postForgotPassword(email)
    setBusy(false)
    if (result.ok) setNotice(NEUTRAL)
    else setError(result.message)
  }

  return (
    <div className="auth-card">
      <h1>Quên mật khẩu</h1>
      <form onSubmit={(e) => void submit(e)}>
        {error && <p role="alert" className="msg msg--error">{error}</p>}
        {notice && <p role="status" className="msg msg--ok">{notice}</p>}
        <label className="field">Email
          <input type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>
        <button className="btn btn--primary" type="submit" disabled={busy}>Gửi liên kết đặt lại</button>
      </form>
      <div className="auth-links"><Link href="/login">Quay lại đăng nhập</Link></div>
    </div>
  )
}
