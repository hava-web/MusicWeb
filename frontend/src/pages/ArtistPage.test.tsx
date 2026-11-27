import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { ArtistPage } from './ArtistPage'

const artist = { id: 'ar1', name: 'Sơn Tùng', bio: null, imageKey: null, topTracks: [], albums: [] }

describe('ArtistPage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
    window.history.replaceState(null, '', '/artists/ar1')
  })

  it('ArtistPage_FollowButton_RedirectsGuestToLogin', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(401), 'GET /api/artists/ar1': () => json(200, artist) })
    renderWithProviders(<ArtistPage id="ar1" />)
    const btn = await screen.findByRole('button', { name: 'Theo dõi' })
    await waitFor(() => expect(btn).toBeEnabled())
    await userEvent.click(btn)
    expect(window.location.pathname).toBe('/login')
    expect(calls.some((c) => c.key.includes('/api/me/follows'))).toBe(false)
  })

  it('ArtistPage_FollowButton_SignedInSendsPutWithCsrfHeader', async () => {
    const { calls } = mockFetch({
      'GET /api/auth/me': () => json(200, { id: 'u', email: 'a@b.co', displayName: 'A', role: 'user' }),
      'GET /api/artists/ar1': () => json(200, artist),
      'GET /api/me/follows/ar1': () => json(200, { active: false }),
      'GET /api/auth/csrf': () => json(200, { token: 'tok' }),
      'PUT /api/me/follows/ar1': () => json(204),
    })
    renderWithProviders(<ArtistPage id="ar1" />)
    await userEvent.click(await screen.findByRole('button', { name: 'Theo dõi' }))
    expect(await screen.findByRole('button', { name: 'Đang theo dõi' })).toBeInTheDocument()
    const put = calls.find((c) => c.key === 'PUT /api/me/follows/ar1')!
    expect((put.init!.headers as Record<string, string>)['X-XSRF-TOKEN']).toBe('tok')
  })
})
