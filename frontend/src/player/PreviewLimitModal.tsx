import { useEffect } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { Link } from '../app/router'
import { usePlayer } from './PlayerContext'

export function PreviewLimitModal() {
  const { previewLimitReached, dismissPreviewLimit } = usePlayer()
  const { openLoginModal } = useAuth()

  useEffect(() => {
    if (!previewLimitReached) return
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') dismissPreviewLimit() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [previewLimitReached, dismissPreviewLimit])

  if (!previewLimitReached) return null
  const signIn = () => {
    dismissPreviewLimit()
    openLoginModal()
  }
  return (
    <div className="modal-backdrop" onClick={dismissPreviewLimit}>
      <div
        className="modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="preview-limit-title"
        onClick={(e) => e.stopPropagation()}
      >
        <h2 id="preview-limit-title">Đăng nhập để nghe tiếp</h2>
        <p>Bạn đã nghe hết 30 giây nghe thử. Đăng nhập để nghe trọn bài, hàng đợi của bạn vẫn được giữ.</p>
        <div className="shell__actions">
          <button className="btn btn--primary" onClick={signIn} autoFocus>Đăng nhập</button>
          <Link className="btn btn--ghost" href="/register" onClick={dismissPreviewLimit}>Đăng ký</Link>
          <button className="btn btn--ghost" onClick={dismissPreviewLimit}>Để sau</button>
        </div>
      </div>
    </div>
  )
}
