import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { TopbarSearch } from './TopbarSearch'

const results = {
  tracks: [{ id: 't1', title: 'Flower Song', artistId: 'r1', artistName: 'Mika', albumId: 'al1', albumTitle: 'Bloom', coverUrl: null, durationMs: 1000, playsCount: 0 }],
  albums: [{ id: 'al1', title: 'Flower Album', artistId: 'r1', artistName: 'Mika', releaseYear: 2020, coverUrl: null }],
  artists: [{ id: 'r1', name: 'Flower Artist', isVerified: false, imageUrl: null }],
}

beforeEach(() => {
  resetCsrfToken()
  window.history.pushState(null, '', '/')
})

describe('TopbarSearch suggestions', () => {
  it('shows grouped suggestions while typing and opens the highlighted album with Enter', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/search?q=flower': () => json(200, results),
    })
    renderWithProviders(<TopbarSearch />)
    const user = userEvent.setup()
    await user.type(screen.getByRole('searchbox', { name: 'Tìm kiếm' }), 'flower')

    const options = await screen.findAllByRole('option')
    expect(options.map((o) => o.textContent)).toEqual(
      expect.arrayContaining([expect.stringContaining('Flower Song'), expect.stringContaining('Flower Album'), expect.stringContaining('Flower Artist')]),
    )

    await user.keyboard('{ArrowDown}{ArrowDown}{Enter}') // first track, then the album
    await waitFor(() => expect(window.location.pathname).toBe('/albums/al1'))
  })

  it('submits to the search page on Enter with nothing highlighted', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/search?q=flower': () => json(200, results),
    })
    renderWithProviders(<TopbarSearch />)
    const user = userEvent.setup()
    await user.type(screen.getByRole('searchbox', { name: 'Tìm kiếm' }), 'flower{Enter}')
    await waitFor(() => expect(window.location.pathname).toBe('/search'))
    expect(window.location.search).toBe('?q=flower')
  })
})
