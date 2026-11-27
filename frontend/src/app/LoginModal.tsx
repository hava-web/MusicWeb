import { useEffect } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { LoginForm } from '../pages/LoginPage'

export function LoginModal() {
  const { loginModalOpen, closeLoginModal } = useAuth()
  useEffect(() => {
    if (!loginModalOpen) return
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') closeLoginModal() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [loginModalOpen, closeLoginModal])
  if (!loginModalOpen) return null
  return (
    <div className="modal-backdrop" onClick={closeLoginModal}>
      <div className="modal" role="dialog" aria-modal="true" aria-label="Đăng nhập" onClick={(e) => e.stopPropagation()}>
        <LoginForm onDone={closeLoginModal} />
        <div className="shell__actions">
          <button className="btn btn--ghost" onClick={closeLoginModal}>Đóng</button>
        </div>
      </div>
    </div>
  )
}
