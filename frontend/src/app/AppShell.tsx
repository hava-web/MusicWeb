import { useState, type ReactNode } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { Link } from './router'

type Props = { children: ReactNode; rightPanel?: ReactNode; player?: ReactNode }

export function AppShell({ children, rightPanel, player }: Props) {
  const { user, status, logout, openLoginModal } = useAuth()
  const [navOpen, setNavOpen] = useState(false)
  const [light, setLight] = useState(() => document.documentElement.dataset.theme === 'light')

  const toggleTheme = () => {
    const next = !light
    setLight(next)
    if (next) document.documentElement.dataset.theme = 'light'
    else delete document.documentElement.dataset.theme
  }

  return (
    <div className={rightPanel ? 'shell shell--with-panel' : 'shell'}>
      <div className="shell__bar">
        <span className="shell__brand" style={{ margin: 0 }}>MusicWeb</span>
        <button
          className="btn btn--ghost"
          aria-expanded={navOpen}
          aria-controls="shell-side"
          onClick={() => setNavOpen((v) => !v)}
        >
          Menu
        </button>
      </div>
      <aside id="shell-side" className={`panel shell__side${navOpen ? ' shell__side--open' : ''}`}>
        <div className="shell__brand">MusicWeb</div>
        <nav className="shell__nav" aria-label="Điều hướng chính" onClick={() => setNavOpen(false)}>
          <Link href="/">Trang chủ</Link>
          <Link href="/search">Tìm kiếm</Link>
          {status === 'signedIn' && <Link href="/library">Thư viện</Link>}
          {status === 'signedIn' && <Link href="/liked">Bài hát đã thích</Link>}
        </nav>
        <div className="shell__actions">
          {status === 'signedIn' && user ? (
            <>
              <span>{user.displayName}</span>
              <button className="btn btn--ghost" onClick={() => void logout()}>Đăng xuất</button>
            </>
          ) : (
            <>
              <button className="btn btn--primary" onClick={openLoginModal}>Đăng nhập</button>
              <Link className="btn btn--ghost" href="/register">Đăng ký</Link>
            </>
          )}
          <button className="btn btn--ghost" onClick={toggleTheme}>{light ? 'Giao diện tối' : 'Giao diện sáng'}</button>
        </div>
      </aside>
      <main className="panel shell__main">{children}</main>
      {rightPanel && <aside className="panel shell__panel">{rightPanel}</aside>}
      <div className="shell__player">{player}</div>
    </div>
  )
}
