import { screen } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { LibraryPage } from './LibraryPage'

const me = { id: '1', email: 'a@b.c', displayName: 'Lan Anh', role: 'Listener', authProvider: 'Password' }

function setup(search: string) {
  window.history.pushState(null, '', `/library${search}`)
  mockFetch({
    'GET /api/auth/me': () => json(200, me),
    'GET /api/me/playlists': () => json(200, []),
  })
  return renderWithProviders(<LibraryPage />)
}

describe('LibraryPage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
  })

  it('focuses the playlist name field when opened with ?new=1', async () => {
    setup('?new=1')
    const input = await screen.findByLabelText(/Tên playlist/)
    expect(input).toHaveFocus()
  })

  it('does not steal focus without the flag', async () => {
    setup('')
    const input = await screen.findByLabelText(/Tên playlist/)
    expect(input).not.toHaveFocus()
  })
})
