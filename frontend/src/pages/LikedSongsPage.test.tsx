import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { AddToPlaylistMenu } from '../components/AddToPlaylistMenu'
import { LikedSongsPage } from './LikedSongsPage'

const me = { id: 'u1', email: 'a@b.c', displayName: 'An', role: 'user' }
beforeEach(() => { resetCsrfToken(); vi.unstubAllGlobals(); window.history.replaceState(null, '', '/') })

describe('LikedSongsPage', () => {
  it('greys unavailable rows and unlikes with DELETE', async () => {
    const { calls } = mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/auth/csrf': () => json(200, { token: 'x' }),
      'GET /api/me/liked': () => json(200, [
        { id: 't1', isAvailable: true, title: 'Một', albumId: 'a', artistName: 'X', durationMs: 1000 },
        { id: 't2', isAvailable: false, title: null, albumId: null, artistName: null, durationMs: null },
      ]),
      'DELETE /api/me/liked/t1': () => json(204),
    })
    renderWithProviders(<LikedSongsPage />)
    await screen.findByText('Một')
    expect(screen.getByRole('button', { name: 'Phát Không khả dụng' })).toBeDisabled()
    await userEvent.click(screen.getByRole('button', { name: 'Tùy chọn cho Một' }))
    await userEvent.click(screen.getByRole('menuitem', { name: 'Bỏ thích' }))
    await waitFor(() => expect(calls.some((c) => c.key === 'DELETE /api/me/liked/t1')).toBe(true))
  })

  it('redirects a guest without a liked request', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<LikedSongsPage />)
    await waitFor(() => expect(window.location.pathname).toBe('/login'))
    expect(calls).toHaveLength(1)
  })
})

describe('AddToPlaylistMenu', () => {
  const routes = (status: number, body?: unknown) => ({
    'GET /api/auth/me': () => json(200, me),
    'GET /api/auth/csrf': () => json(200, { token: 'x' }),
    'GET /api/me/playlists': () => json(200, [{ id: 'p1', name: 'Danh sách', trackCount: 0, createdAt: '' }]),
    'POST /api/me/playlists/p1/tracks': () => json(status, body),
  })
  const open = async () => {
    renderWithProviders(<AddToPlaylistMenu trackId="t9" />)
    await waitFor(() => expect(screen.getByRole('button', { name: 'Thêm vào playlist' })).toBeInTheDocument())
    await new Promise((r) => setTimeout(r, 20)) // let /me resolve
    await userEvent.click(screen.getByRole('button', { name: 'Thêm vào playlist' }))
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Danh sách' }))
  }

  it('adds the track with its id', async () => {
    const { calls } = mockFetch(routes(204))
    await open()
    const post = calls.find((c) => c.key === 'POST /api/me/playlists/p1/tracks')!
    expect(JSON.parse(post.init!.body as string)).toEqual({ trackId: 't9' })
  })

  it('treats already-in-playlist 409 as a silent no-op', async () => {
    mockFetch(routes(409, { message: 'Bài hát đã có trong playlist.' }))
    await open()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('shows fixed limit copy for the limit 409 and generic copy otherwise', async () => {
    mockFetch(routes(409, { message: 'Đã đạt giới hạn.' }))
    await open()
    expect(await screen.findByText('Đã đạt giới hạn. Vui lòng xóa bớt để thêm mới.')).toBeInTheDocument()
  })

  it('shows generic copy for other errors', async () => {
    mockFetch(routes(500))
    await open()
    expect(await screen.findByText('Có lỗi xảy ra. Thử lại sau.')).toBeInTheDocument()
  })
})
