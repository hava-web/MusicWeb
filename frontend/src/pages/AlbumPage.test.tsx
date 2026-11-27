import { screen } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { AlbumPage } from './AlbumPage'

const album = {
  id: 'al1', title: 'Chúng Ta', artistId: 'ar1', artistName: 'Sơn Tùng', releaseYear: 2020, coverKey: null,
  tracks: [
    { id: 't1', title: 'Một', artistId: 'ar1', artistName: 'Sơn Tùng', albumId: 'al1', albumTitle: 'Chúng Ta', coverKey: null, durationMs: 185000, playsCount: 1 },
    { id: 't2', title: 'Hai', artistId: 'ar1', artistName: 'Sơn Tùng', albumId: 'al1', albumTitle: 'Chúng Ta', coverKey: null, durationMs: 60000, playsCount: 1 },
  ],
}

describe('AlbumPage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
  })

  it('AlbumPage_ShowsDurationAsMSS', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(401), 'GET /api/albums/al1': () => json(200, album) })
    renderWithProviders(<AlbumPage id="al1" />)
    const d = await screen.findByText('3:05')
    expect(screen.getByText('1:00')).toBeInTheDocument()
    expect(d).toHaveClass('duration')
  })
})
