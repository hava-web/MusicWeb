import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { PlayerBar } from '../player/PlayerBar'
import { PlayerProvider } from '../player/PlayerProvider'
import { AppShell } from './AppShell'
import { LoginModal } from './LoginModal'

const me = { id: '1', email: 'a@b.c', displayName: 'Lan Anh', role: 'user' }

function setup(user: typeof me | null) {
  mockFetch({ 'GET /api/auth/me': () => (user ? json(200, user) : json(401)) })
  return renderWithProviders(
    <AppShell rightPanel={<p>nội dung đang phát</p>} player={<div>player</div>}>
      <h1>Trang</h1>
    </AppShell>,
  )
}

describe('AppShell', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
    window.history.pushState(null, '', '/')
  })

  it('AppShell_Guest_RendersLandmarksAndLibrarySidebar', async () => {
    setup(null)
    const side = screen.getByRole('complementary', { name: 'Thư viện của bạn' })
    expect(within(side).getByText('Cadence')).toBeInTheDocument()
    const nav = within(side).getByRole('navigation', { name: 'Điều hướng chính' })
    expect(within(nav).getByRole('link', { name: 'Trang chủ' })).toBeInTheDocument()
    expect(within(nav).getByRole('link', { name: 'Tìm kiếm' })).toBeInTheDocument()
    expect(within(side).getByRole('heading', { name: 'Thư viện của bạn' })).toBeInTheDocument()
    expect(within(side).getByRole('button', { name: 'Tạo mới' })).toBeInTheDocument()
    for (const chip of ['Danh sách phát', 'Nghệ sĩ', 'Album']) expect(within(side).getByRole('button', { name: chip })).toBeInTheDocument()
    expect(screen.getByRole('main')).toContainElement(screen.getByRole('heading', { name: 'Trang' }))
    expect(await screen.findByRole('button', { name: 'Đăng nhập' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Đăng ký' })).toBeInTheDocument()
  })

  it('AppShell_Guest_LibraryChipsAndPlusOpenSignInDialog', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(
      <>
        <AppShell rightPanel={<p>nội dung đang phát</p>} player={<div>player</div>}>
          <h1>Trang</h1>
        </AppShell>
        <LoginModal />
      </>,
    )
    const side = screen.getByRole('complementary', { name: 'Thư viện của bạn' })
    await screen.findByRole('button', { name: 'Đăng nhập' }) // wait until the guest state is known
    await userEvent.click(within(side).getByRole('button', { name: 'Nghệ sĩ' }))
    expect(await screen.findByRole('dialog', { name: 'Đăng nhập' })).toBeInTheDocument()
    expect(within(side).getByRole('button', { name: 'Nghệ sĩ' })).toHaveAttribute('aria-pressed', 'false')
    await userEvent.click(within(side).getByRole('button', { name: 'Tạo mới' }))
    expect(screen.getByRole('dialog', { name: 'Đăng nhập' })).toBeInTheDocument()
    expect(window.location.pathname).toBe('/')
  })

  it('AppShell_SignedIn_PlusOpensLibraryWithNewPlaylistFlag', async () => {
    setup(me)
    const side = screen.getByRole('complementary', { name: 'Thư viện của bạn' })
    await screen.findByText('Lan Anh')
    await userEvent.click(within(side).getByRole('button', { name: 'Tạo mới' }))
    expect(window.location.pathname).toBe('/library')
    expect(window.location.search).toBe('?new=1')
  })

  it('AppShell_RightPanel_HasTabs', () => {
    setup(null)
    const panel = screen.getByRole('complementary', { name: 'Bảng đang phát' })
    for (const t of ['Đang phát', 'Lời bài hát', 'Bạn bè']) expect(within(panel).getByRole('tab', { name: t })).toBeInTheDocument()
    expect(within(panel).getByText('nội dung đang phát')).toBeInTheDocument()
  })

  it('AppShell_SignedIn_ShowsDisplayNameAndLogout', async () => {
    setup(me)
    expect(await screen.findByText('Lan Anh')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Đăng xuất' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Đăng nhập' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Studio Panel' })).not.toBeInTheDocument()
  })

  it('AppShell_Admin_StudioPanelLinksToAdminArtists', async () => {
    setup({ ...me, role: 'Admin' })
    expect(await screen.findByRole('link', { name: 'Studio Panel' })).toHaveAttribute('href', '/admin/artists')
  })

  it('AppShell_TopBarSearch_NavigatesToSearchPageWithQuery', async () => {
    setup(null)
    const box = screen.getByRole('searchbox', { name: 'Tìm kiếm' })
    expect(box).toHaveAttribute('placeholder', 'Bạn muốn nghe gì?')
    await userEvent.type(box, 'mỹ tâm{Enter}')
    expect(window.location.pathname).toBe('/search')
    expect(new URLSearchParams(window.location.search).get('q')).toBe('mỹ tâm')
  })

  it('AppShell_MenuButton_TogglesSlideInSidebar', async () => {
    setup(null)
    const btn = screen.getByRole('button', { name: 'Mở menu thư viện' })
    const side = screen.getByRole('complementary', { name: 'Thư viện của bạn' })
    expect(btn).toHaveAttribute('aria-expanded', 'false')
    await userEvent.click(btn)
    expect(btn).toHaveAttribute('aria-expanded', 'true')
    expect(side).toHaveClass('shell__side--open')
  })

  it('AppShell_IconButtons_HaveVietnameseLabels', () => {
    setup(null)
    for (const n of ['Quay lại', 'Tiến tới', 'Thông báo']) expect(screen.getByRole('button', { name: n })).toBeInTheDocument()
  })
})

describe('AppShell library list', () => {
  beforeEach(() => { resetCsrfToken(); vi.unstubAllGlobals(); window.history.pushState(null, '', '/') })

  it('Library_Guest_ShowsPrompt_NoLibraryRequest', async () => {
    const { fn } = mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<AppShell><h1>Trang</h1></AppShell>)
    expect(await screen.findByText(/để xem thư viện của bạn/)).toBeInTheDocument()
    expect(fn.mock.calls.map((c) => String(c[0])).filter((u) => u.startsWith('/api/me'))).toHaveLength(0)
  })

  it('Library_SignedIn_ShowsRowsAndFiltersByChip', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/me/playlists': () => json(200, [{ id: 'p1', name: 'Chill', trackCount: 3, createdAt: '2026-01-01T00:00:00Z' }]),
      'GET /api/me/follows': () => json(200, [{ id: 'ar1', name: 'Mỹ Tâm', imageKey: null }]),
      'GET /api/me/saved-albums': () => json(200, [{ id: 'al1', title: 'Hồng Nhan', coverKey: null, artistName: 'Mỹ Tâm' }]),
    })
    renderWithProviders(<AppShell><h1>Trang</h1></AppShell>)
    const list = await screen.findByRole('list', { name: 'Danh sách thư viện' })
    expect(await within(list).findByRole('link', { name: /Chill/ })).toHaveAttribute('href', '/playlists/p1')
    expect(await within(list).findByRole('link', { name: /^Mỹ Tâm/ })).toHaveAttribute('href', '/artists/ar1')
    expect(await within(list).findByRole('link', { name: /Hồng Nhan/ })).toHaveAttribute('href', '/albums/al1')
    await userEvent.click(screen.getByRole('button', { name: 'Album' }))
    expect(within(list).queryByRole('link', { name: /Chill/ })).not.toBeInTheDocument()
    expect(within(list).getByRole('link', { name: /Hồng Nhan/ })).toBeInTheDocument()
  })
})

describe('AppShell queue toggle at wide widths', () => {
  const wide = (matches: boolean) =>
    vi.stubGlobal('matchMedia', (q: string) => ({ matches, media: q, addEventListener() {}, removeEventListener() {}, addListener() {}, removeListener() {}, onchange: null, dispatchEvent: () => false }))

  it('QueueButton_Wide_CollapsesAndExpandsPanel', async () => {
    wide(true)
    mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(
      <PlayerProvider>
        <AppShell rightPanel={<p>nội dung đang phát</p>} player={<PlayerBar />}><h1>Trang</h1></AppShell>
      </PlayerProvider>,
    )
    const btn = screen.getByRole('button', { name: 'Hàng đợi' })
    const panel = screen.getByRole('complementary', { name: 'Bảng đang phát' })
    const shell = panel.closest('.shell')!
    expect(btn).toHaveAttribute('aria-pressed', 'true')
    expect(panel).toHaveClass('shell__panel--open')
    expect(shell).not.toHaveClass('shell--panel-closed')
    await userEvent.click(btn)
    expect(btn).toHaveAttribute('aria-pressed', 'false')
    expect(panel).not.toHaveClass('shell__panel--open')
    expect(shell).toHaveClass('shell--panel-closed')
    await userEvent.click(btn)
    expect(btn).toHaveAttribute('aria-pressed', 'true')
    expect(shell).not.toHaveClass('shell--panel-closed')
  })

  it('Library_PlaylistSubtitle_AlwaysShowsTrackCount', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/me/playlists': () => json(200, [{ id: 'p1', name: 'Chill', trackCount: 3, createdAt: '2026-01-01T00:00:00Z' }]),
      'GET /api/me/follows': () => json(200, []),
      'GET /api/me/saved-albums': () => json(200, []),
    })
    renderWithProviders(<AppShell><h1>Trang</h1></AppShell>)
    const link = await screen.findByRole('link', { name: /Chill/ })
    expect(link).toHaveTextContent('Danh sách phát · 3 bài')
    expect(link).not.toHaveTextContent('Lan Anh')
  })
})
