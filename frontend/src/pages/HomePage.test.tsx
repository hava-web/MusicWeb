import { screen } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { HomePage } from './HomePage'
import { addRecentlyPlayed, readRecentlyPlayed } from './recentlyPlayed'

const home = {
  shelves: [{
    id: 's1', title: 'Nổi bật', items: [
      { type: 'album', id: 'al1', title: 'Chúng Ta', subtitle: 'Sơn Tùng', imageUrl: '/api/images/album/al1', artistId: 'ar1', artistName: 'Sơn Tùng', albumId: null, albumTitle: null, durationMs: null },
      { type: 'track', id: 't1', title: 'Một', subtitle: 'Sơn Tùng', imageUrl: null, artistId: 'ar1', artistName: 'Sơn Tùng', albumId: 'al1', albumTitle: 'Chúng Ta', durationMs: 1000 },
      { type: 'artist', id: 'ar1', title: 'Sơn Tùng', subtitle: null, imageUrl: null, artistId: null, artistName: null, albumId: null, albumTitle: null, durationMs: null },
    ],
  }],
}
const genres = [
  { id: 'g1', name: 'Pop', hasImage: true, imageUrl: '/api/images/genre/g1' },
  { id: 'g2', name: 'Rock', hasImage: false, imageUrl: null },
]

function routes(h: unknown, g: unknown) {
  mockFetch({ 'GET /api/auth/me': () => json(401), 'GET /api/home': () => json(200, h), 'GET /api/genres': () => json(200, g) })
}

describe('HomePage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
    localStorage.clear()
  })

  it('renders shelves, links and Hiển thị tất cả', async () => {
    routes(home, genres)
    renderWithProviders(<HomePage />)
    expect(await screen.findByRole('heading', { name: 'Nổi bật' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /Chúng Ta/ })).toHaveAttribute('href', '/albums/al1')
    expect(screen.getByRole('link', { name: /Một/ })).toHaveAttribute('href', '/albums/al1')
    expect(screen.getByRole('link', { name: 'Sơn Tùng' })).toHaveAttribute('href', '/artists/ar1')
    expect(screen.getByRole('button', { name: 'Hiển thị tất cả' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Tất cả' })).toHaveAttribute('aria-pressed', 'true')
  })

  it('genre tiles link to /genres/:id', async () => {
    routes(home, genres)
    renderWithProviders(<HomePage />)
    expect(await screen.findByRole('link', { name: 'Pop' })).toHaveAttribute('href', '/genres/g1')
    expect(screen.getByRole('link', { name: 'Rock' })).toHaveAttribute('href', '/genres/g2')
  })

  it('shows recent cards from localStorage', async () => {
    addRecentlyPlayed({ id: 'al9', kind: 'album', title: 'Gần đây', subtitle: 'X', imageUrl: null })
    routes({ shelves: [] }, [])
    renderWithProviders(<HomePage />)
    expect(await screen.findByRole('link', { name: /Gần đây/ })).toHaveAttribute('href', '/albums/al9')
  })

  it('shows the empty state', async () => {
    routes({ shelves: [] }, [])
    renderWithProviders(<HomePage />)
    expect(await screen.findByText('Chưa có nội dung để hiển thị.')).toBeInTheDocument()
    expect(screen.queryByText('Tìm kiếm gần đây')).not.toBeInTheDocument()
  })

  it('shows a skeleton while loading', () => {
    routes(home, genres)
    renderWithProviders(<HomePage />)
    expect(screen.getByTestId('home-skeleton')).toBeInTheDocument()
  })
})

describe('recentlyPlayed', () => {
  beforeEach(() => { vi.restoreAllMocks(); localStorage.clear() })

  it('caps at 8 and de-duplicates', () => {
    for (let i = 0; i < 12; i++) addRecentlyPlayed({ id: `a${i}`, kind: 'album', title: `T${i}`, subtitle: '', imageUrl: null })
    addRecentlyPlayed({ id: 'a11', kind: 'album', title: 'T11', subtitle: '', imageUrl: null })
    const r = readRecentlyPlayed()
    expect(r).toHaveLength(8)
    expect(r[0].id).toBe('a11')
  })

  it('survives throwing localStorage', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('x') })
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('x') })
    expect(readRecentlyPlayed()).toEqual([])
    expect(() => addRecentlyPlayed({ id: 'a', kind: 'artist', title: 'A', subtitle: '', imageUrl: null })).not.toThrow()
  })
})
