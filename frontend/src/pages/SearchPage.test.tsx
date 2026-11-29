import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { SearchPage } from './SearchPage'

describe('SearchPage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
    localStorage.clear()
  })

  it('SearchPage_EmptyQuery_ShowsRecentSearchesFromLocalStorage', async () => {
    localStorage.setItem('mw.recentSearches', JSON.stringify(['sơn tùng', 'mỹ tâm']))
    mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<SearchPage />)
    expect(await screen.findByText('sơn tùng')).toBeInTheDocument()
    expect(screen.getByText('mỹ tâm')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Xóa' }))
    expect(screen.queryByText('sơn tùng')).not.toBeInTheDocument()
    expect(localStorage.getItem('mw.recentSearches')).toBeNull()
  })

  it('SearchPage_CorruptStorage_DoesNotCrash', async () => {
    localStorage.setItem('mw.recentSearches', '{not json')
    mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<SearchPage />)
    expect(await screen.findByRole('searchbox')).toBeInTheDocument()
  })

  it('SearchPage_EmptyQuery_ShowsGenreTilesLinkingToGenre', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/genres': () => json(200, [{ id: 'g1', name: 'Pop', hasImage: true, imageUrl: '/api/images/genre/g1' }]),
    })
    renderWithProviders(<SearchPage />)
    const tile = await screen.findByRole('link', { name: /Pop/ })
    expect(tile).toHaveAttribute('href', '/genres/g1')
    expect(screen.getByRole('heading', { name: 'Duyệt tất cả' })).toBeInTheDocument()
  })

  it('SearchPage_Typing_DebouncesToOneRequestAndSkipsEmpty', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    try {
      const { calls } = mockFetch({
        'GET /api/auth/me': () => json(401),
        'GET /api/genres': () => json(200, []),
        'GET /api/search?q=moi': () => json(200, { tracks: [], albums: [], artists: [] }),
      })
      renderWithProviders(<SearchPage />)
      const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime })
      await user.type(screen.getByRole('searchbox'), 'moi')
      expect(calls.filter((c) => c.key.includes('/api/search'))).toHaveLength(0)
      await act(async () => { await vi.advanceTimersByTimeAsync(200) })
      expect(calls.filter((c) => c.key.includes('/api/search'))).toHaveLength(0)
      await act(async () => { await vi.advanceTimersByTimeAsync(200) })
      await screen.findByText(/Không có kết quả/)
      expect(calls.filter((c) => c.key.includes('/api/search'))).toHaveLength(1)
      expect(window.location.search).toBe('?q=moi')
    } finally {
      vi.useRealTimers()
      window.history.replaceState(null, '', '/')
    }
  })

  it('SearchPage_Results_GroupsHiddenWhenEmptyAndSavesRecentCapped', async () => {
    window.history.replaceState(null, '', '/search?q=moi')
    localStorage.setItem('mw.recentSearches', JSON.stringify(Array.from({ length: 10 }, (_, i) => `q${i}`)))
    mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/search?q=moi': () => json(200, {
        tracks: [{ id: 't1', title: 'Một', artistId: 'a', artistName: 'Sơn', albumId: 'al', albumTitle: 'Chúng Ta', coverUrl: null, durationMs: 185000, playsCount: 1 }],
        albums: [], artists: [{ id: 'a', name: 'Sơn', isVerified: false, imageUrl: null }],
      }),
    })
    try {
      renderWithProviders(<SearchPage />)
      expect(await screen.findByRole('heading', { name: 'Bài hát' })).toBeInTheDocument()
      expect(screen.getByRole('heading', { name: 'Nghệ sĩ' })).toBeInTheDocument()
      expect(screen.queryByRole('heading', { name: 'Album' })).not.toBeInTheDocument()
      expect(screen.getByText('3:05')).toHaveClass('duration')
      expect(screen.getByRole('link', { name: /Sơn/ })).toHaveAttribute('href', '/artists/a')
      const saved = JSON.parse(localStorage.getItem('mw.recentSearches')!) as string[]
      expect(saved).toHaveLength(10)
      expect(saved[0]).toBe('moi')
    } finally {
      window.history.replaceState(null, '', '/')
    }
  })
})
