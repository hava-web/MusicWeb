import { useState, type FormEvent } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { Link, navigate } from '../app/router'

export const GOOGLE_ERRORS: Record<string, string> = {
  google_unverified: 'Email Google chưa được xác minh. Hãy xác minh email trên Google rồi thử lại.',
  google_failed: 'Đăng nhập Google không thành công. Thử lại sau.',
}

/** Maps the callback's error query value to fixed copy; unknown values never reach the page raw. */
export function googleErrorMessage(code: string | null): string | null {
  if (code === null) return null
  return Object.hasOwn(GOOGLE_ERRORS, code) ? GOOGLE_ERRORS[code] : GOOGLE_ERRORS.google_failed
}

export function LoginForm({ onDone }: { onDone?: () => void }) {
  const { login } = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(() =>
    googleErrorMessage(new URLSearchParams(window.location.search).get('error')),
  )
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    const result = await login(email, password)
    setBusy(false)
    if (result.ok) onDone?.()
    else setError(result.message)
  }

  return (
    <div className="auth-card">
      <h1>Đăng nhập</h1>
      <form onSubmit={(e) => void submit(e)}>
        {error && <p role="alert" className="msg msg--error">{error}</p>}
        <label className="field">Email
          <input type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
        </label>
        <label className="field">Mật khẩu
          <input type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
        </label>
        <button className="btn btn--primary" type="submit" disabled={busy}>Đăng nhập</button>
        <div className="divider">hoặc</div>
        <a className="btn btn--ghost" href="/api/auth/google/start">Tiếp tục với Google</a>
      </form>
      <div className="auth-links">
        <Link href="/forgot-password">Quên mật khẩu?</Link>
        <Link href="/register">Tạo tài khoản</Link>
      </div>
    </div>
  )
}

export function LoginPage() {
  return <LoginForm onDone={() => navigate('/')} />
}
