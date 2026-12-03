import { useState, type FormEvent, type ReactNode } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { Icon } from '../components/Icon'
import { usePlayer } from '../player/PlayerContext'
import { LibraryList, type LibraryFilter } from './LibraryList'
import { Link, navigate } from './router'


type Props = { children: ReactNode; rightPanel?: ReactNode; player?: ReactNode }

const CHIPS: LibraryFilter[] = ['Danh sách phát', 'Nghệ sĩ', 'Album']
const TABS = ['Đang phát', 'Lời bài hát', 'Bạn bè']

export function AppShell({ children, rightPanel, player }: Props) {
  const { user, status, logout, openLoginModal } = useAuth()
  const { queueOpen, toggleQueue } = usePlayer()
  const [navOpen, setNavOpen] = useState(false)
  const [chip, setChip] = useState<LibraryFilter | null>(null)
  const [tab, setTab] = useState(TABS[0])
  const [query, setQuery] = useState('')
  // Library actions need an account: guests get the sign-in dialog instead of a dead control.
  const requireSignIn = (): boolean => {
    if (status === 'signedIn') return true
    if (status === 'guest') openLoginModal()
    return false
  }
  const [light, setLight] = useState(() => document.documentElement.dataset.theme === 'light')

  const toggleTheme = () => {
    const next = !light
    setLight(next)
    if (next) document.documentElement.dataset.theme = 'light'
    else delete document.documentElement.dataset.theme
  }

  const submitSearch = (e: FormEvent) => {
    e.preventDefault()
    const q = query.trim()
    navigate(q ? `/search?q=${encodeURIComponent(q)}` : '/search')
  }

  const signedIn = status === 'signedIn' && user
  const isAdmin = signedIn && user.role.toLowerCase() === 'admin'

  return (
    <div className={`shell${rightPanel && !queueOpen ? ' shell--panel-closed' : ''}`}>
      {navOpen && <div className="shell__backdrop" onClick={() => setNavOpen(false)} />}
      <aside id="shell-side" aria-label="Thư viện của bạn" className={`shell__side${navOpen ? ' shell__side--open' : ''}`}>
        <div className="panel shell__nav-card">
          <Link href="/" className="brand" aria-label="Cadence, về trang chủ">
            <span className="brand__mark"><Icon name="note" size={18} /></span>
            <span className="brand__name">Cadence</span>
          </Link>
          <nav className="shell__nav" aria-label="Điều hướng chính" onClick={() => setNavOpen(false)}>
            <Link href="/"><Icon name="home" /> Trang chủ</Link>
            <Link href="/search"><Icon name="search" /> Tìm kiếm</Link>
            {signedIn && <Link href="/library">Thư viện</Link>}
            {signedIn && <Link href="/liked">Bài hát đã thích</Link>}
          </nav>
        </div>
        <div className="panel shell__library">
          <div className="row">
            <h2 className="shell__library-title">Thư viện của bạn</h2>
            <button className="icon-btn" aria-label="Tạo mới"
              onClick={() => { if (requireSignIn()) navigate('/library?new=1') }}><Icon name="plus" /></button>
          </div>
          <div className="chips" role="group" aria-label="Lọc thư viện">
            {CHIPS.map((c) => (
              <button key={c} className="chip" aria-pressed={chip === c}
                onClick={() => { if (requireSignIn()) setChip(chip === c ? null : c) }}>{c}</button>
            ))}
          </div>
          <LibraryList filter={chip} />
        </div>
      </aside>

      <div className="panel shell__centre">
        <header className="topbar">
          <button
            className="icon-btn topbar__menu"
            aria-label="Mở menu thư viện"
            aria-expanded={navOpen}
            aria-controls="shell-side"
            onClick={() => setNavOpen((v) => !v)}
          >
            <Icon name="menu" />
          </button>
          <button className="icon-btn icon-btn--filled" aria-label="Quay lại" onClick={() => window.history.back()}><Icon name="back" /></button>
          <button className="icon-btn icon-btn--filled" aria-label="Tiến tới" onClick={() => window.history.forward()}><Icon name="forward" /></button>
          <form role="search" className="topbar__search" onSubmit={submitSearch}>
            <Icon name="search" />
            <input
              type="search"
              aria-label="Tìm kiếm"
              placeholder="Bạn muốn nghe gì?"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
            />
          </form>
          <div className="topbar__actions">
            {isAdmin && <Link className="btn btn--ghost btn--sm" href="/admin/artists"><Icon name="studio" size={16} /> Studio Panel</Link>}
            <button className="icon-btn" aria-label={light ? 'Giao diện tối' : 'Giao diện sáng'} onClick={toggleTheme}><Icon name="theme" /></button>
            <button className="icon-btn" aria-label="Thông báo"><Icon name="bell" /></button>
            {signedIn ? (
              <>
                <span className="avatar" aria-hidden="true">{user.displayName.trim().charAt(0).toUpperCase()}</span>
                <span className="topbar__name">{user.displayName}</span>
                <button className="btn btn--ghost btn--sm" onClick={() => void logout()}>Đăng xuất</button>
              </>
            ) : (
              <>
                <Link className="btn btn--ghost btn--sm" href="/register">Đăng ký</Link>
                <button className="btn btn--primary btn--sm" onClick={openLoginModal}>Đăng nhập</button>
              </>
            )}
          </div>
        </header>
        <main className="shell__main">{children}</main>
      </div>

      {rightPanel && (
        <aside className={`panel shell__panel${queueOpen ? ' shell__panel--open' : ''}`} aria-label="Bảng đang phát">
          <button className="icon-btn shell__panel-close" aria-label="Đóng bảng đang phát" onClick={toggleQueue}>
            <svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true" focusable="false"><path d="M18.3 5.7 12 12l6.3 6.3-1.4 1.4L10.6 13.4 4.3 19.7 2.9 18.3 9.2 12 2.9 5.7l1.4-1.4 6.3 6.3 6.3-6.3z" fill="currentColor" /></svg>
          </button>
          <div className="tabs-bar" role="tablist" aria-label="Bảng đang phát">
            {TABS.map((t) => (
              <button key={t} role="tab" id={`np-tab-${t}`} aria-selected={tab === t} aria-controls="np-body" className="tab" onClick={() => setTab(t)}>{t}</button>
            ))}
          </div>
          <div id="np-body" role="tabpanel" aria-labelledby={`np-tab-${tab}`} className="shell__panel-body">
            {tab === TABS[0] ? rightPanel : <p className="card__sub">Sắp có</p>}
          </div>
        </aside>
      )}
      <div className="shell__player">{player}</div>
    </div>
  )
}
