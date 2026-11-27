import { screen } from '@testing-library/react'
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

  it('SearchPage_Submit_SavesRecentCappedAtTen', async () => {
    localStorage.setItem('mw.recentSearches', JSON.stringify(Array.from({ length: 10 }, (_, i) => `q${i}`)))
    mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/search?q=moi': () => json(200, { tracks: [], albums: [], artists: [] }),
    })
    renderWithProviders(<SearchPage />)
    await userEvent.type(screen.getByRole('searchbox'), 'moi{Enter}')
    const saved = JSON.parse(localStorage.getItem('mw.recentSearches')!) as string[]
    expect(saved).toHaveLength(10)
    expect(saved[0]).toBe('moi')
  })
})
