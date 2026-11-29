import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { PlayerContext, type PlayableTrack, type PlayerApi } from '../player/PlayerContext'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { AlbumPage } from './AlbumPage'
import { TrackTable } from '../components/TrackTable'

const mk = (id: string, title: string, durationMs: number) => ({
  id, title, artistId: 'ar1', artistName: 'Sơn Tùng', albumId: 'al1', albumTitle: 'Chúng Ta', coverUrl: null, durationMs, playsCount: 1,
})
const album = {
  id: 'al1', title: 'Chúng Ta', artistId: 'ar1', artistName: 'Sơn Tùng', releaseYear: 2020, coverUrl: null,
  tracks: [mk('t1', 'Một', 185000), mk('t2', 'Hai', 60000), mk('t3', 'Ba', 61000)],
}

function withPlayer(ui: React.ReactElement, playAlbum = vi.fn()) {
  const api = { playAlbum, playTrack: vi.fn(), enqueue: () => false } as unknown as PlayerApi
  return { playAlbum, ...renderWithProviders(<PlayerContext.Provider value={api}>{ui}</PlayerContext.Provider>) }
}

describe('AlbumPage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
    window.history.replaceState(null, '', '/albums/al1')
  })

  it('AlbumPage_ShowsTableWithHeadersAndDurationAsMSS', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(401), 'GET /api/albums/al1': () => json(200, album) })
    renderWithProviders(<AlbumPage id="al1" />)
    const d = await screen.findByText('3:05')
    expect(screen.getByText('1:00')).toBeInTheDocument()
    expect(d).toHaveClass('duration')
    expect(screen.getByRole('table')).toBeInTheDocument()
    for (const h of ['#', 'Tiêu đề', 'Lượt nghe', 'Thời lượng']) expect(screen.getByRole('columnheader', { name: h })).toBeInTheDocument()
  })

  it('AlbumPage_RowClick_PlaysFromThatIndex', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(401), 'GET /api/albums/al1': () => json(200, album) })
    const { playAlbum } = withPlayer(<AlbumPage id="al1" />)
    await userEvent.click(await screen.findByRole('button', { name: 'Phát Hai' }))
    expect(playAlbum).toHaveBeenCalledTimes(1)
    expect(playAlbum.mock.calls[0][1]).toBe(1)
    expect((playAlbum.mock.calls[0][0] as PlayableTrack[]).map((t) => t.id)).toEqual(['t1', 't2', 't3'])
  })

  it('AlbumPage_Shuffle_PlaysPermutationOfSameTracks', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(401), 'GET /api/albums/al1': () => json(200, album) })
    const { playAlbum } = withPlayer(<AlbumPage id="al1" />)
    await userEvent.click(await screen.findByRole('button', { name: 'Xáo trộn' }))
    expect(playAlbum).toHaveBeenCalledTimes(1)
    const ids = (playAlbum.mock.calls[0][0] as PlayableTrack[]).map((t) => t.id)
    expect([...ids].sort()).toEqual(['t1', 't2', 't3'])
  })

  it('AlbumPage_GuestSave_GoesToLoginWithoutRequest', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(401), 'GET /api/albums/al1': () => json(200, album) })
    renderWithProviders(<AlbumPage id="al1" />)
    await userEvent.click(await screen.findByRole('button', { name: 'Lưu' }))
    expect(window.location.pathname).toBe('/login')
    expect(calls.some((c) => c.key.includes('saved-albums'))).toBe(false)
  })

  it('AlbumPage_SignedInSave_SendsPut', async () => {
    const { calls } = mockFetch({
      'GET /api/auth/me': () => json(200, { id: 'u', email: 'a@b.co', displayName: 'A', role: 'user' }),
      'GET /api/albums/al1': () => json(200, album),
      'GET /api/me/saved-albums/al1': () => json(200, { active: false }),
      'GET /api/auth/csrf': () => json(200, { token: 'tok' }),
      'PUT /api/me/saved-albums/al1': () => json(204),
    })
    renderWithProviders(<AlbumPage id="al1" />)
    await userEvent.click(await screen.findByRole('button', { name: 'Lưu' }))
    expect(await screen.findByRole('button', { name: 'Đã lưu' })).toBeInTheDocument()
    expect(calls.some((c) => c.key === 'PUT /api/me/saved-albums/al1')).toBe(true)
  })

  it('AlbumPage_Unknown_ShowsFixedNotFoundCopy', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(401), 'GET /api/albums/al1': () => json(404, { detail: 'secret' }) })
    renderWithProviders(<AlbumPage id="al1" />)
    expect(await screen.findByText('Không tìm thấy album.')).toBeInTheDocument()
    expect(screen.queryByText(/secret/)).toBeNull()
  })
})

describe('TrackTable', () => {
  it('TrackTable_UnavailableRow_IsNotPlayable', async () => {
    const onPlay = vi.fn()
    const tracks = [
      { id: 'a', title: 'Có', artistName: 'X', durationMs: 1000, isAvailable: true },
      { id: 'b', title: 'Không', artistName: 'X', durationMs: 1000, isAvailable: false },
    ]
    renderWithProviders(<TrackTable tracks={tracks} meta={{}} onPlay={onPlay} />)
    const btn = screen.getByRole('button', { name: 'Phát Không' })
    expect(btn).toBeDisabled()
    await userEvent.click(btn)
    expect(onPlay).not.toHaveBeenCalled()
    expect(within(btn.closest('tr')!).getByText('Không')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Phát Có' }))
    expect(onPlay).toHaveBeenCalledWith(0)
  })
})
