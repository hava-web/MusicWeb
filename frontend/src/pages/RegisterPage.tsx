import { useState, type FormEvent } from 'react'
import { postRegister } from '../auth/api'
import { Link } from '../app/router'

export function RegisterPage() {
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    setNotice(null)
    const result = await postRegister(email, password, displayName)
    setBusy(false)
    if (result.ok) setNotice(result.message ?? '')
    else setError(result.message)
  }

  return (
    <div className="auth-card">
      <h1>Đăng ký</h1>
      <form onSubmit={(e) => void submit(e)}>
        {error && <p role="alert" className="msg msg--error">{error}</p>}
        {notice && <p role="status" className="msg msg--ok">{notice}</p>}
        <label className="field">Email
          <input type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>
        <label className="field">Mật khẩu
          <input type="password" autoComplete="new-password" required minLength={8} value={password} onChange={(e) => setPassword(e.target.value)} />
        </label>
        <label className="field">Tên hiển thị
          <input type="text" autoComplete="nickname" required maxLength={100} value={displayName} onChange={(e) => setDisplayName(e.target.value)} />
        </label>
        <button className="btn btn--primary" type="submit" disabled={busy}>Đăng ký</button>
      </form>
      <div className="auth-links"><Link href="/login">Đã có tài khoản? Đăng nhập</Link></div>
    </div>
  )
}
