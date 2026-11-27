import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useAuth, type AuthContextValue } from '../auth/AuthProvider'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { usePlayer, type PlayableTrack, type PlayerApi } from './PlayerContext'
import { PlayerProvider } from './PlayerProvider'
import { PreviewLimitModal } from './PreviewLimitModal'
import { PlayerBar } from './PlayerBar'
import { NowPlayingPanel } from './NowPlayingPanel'

// jsdom does not implement media playback: fake play/pause/load and a writable currentTime per element.
const media = new WeakMap<HTMLMediaElement, { paused: boolean; time: number }>()
const st = (el: HTMLMediaElement) => {
  let s = media.get(el)
  if (!s) media.set(el, (s = { paused: true, time: 0 }))
  return s
}
const saved: Record<string, PropertyDescriptor | undefined> = {}
const proto = HTMLMediaElement.prototype

beforeEach(() => {
  resetCsrfToken()
  vi.unstubAllGlobals()
  for (const k of ['play', 'pause', 'load', 'paused', 'currentTime']) saved[k] = Object.getOwnPropertyDescriptor(proto, k)
  Object.defineProperty(proto, 'play', {
    configurable: true,
    value: vi.fn(function (this: HTMLMediaElement) {
      st(this).paused = false
      this.dispatchEvent(new Event('play'))
      return Promise.resolve()
    }),
  })
  Object.defineProperty(proto, 'pause', {
    configurable: true,
    value: vi.fn(function (this: HTMLMediaElement) {
      if (!st(this).paused) {
        st(this).paused = true
        this.dispatchEvent(new Event('pause'))
      }
    }),
  })
  Object.defineProperty(proto, 'load', { configurable: true, value: vi.fn() })
  Object.defineProperty(proto, 'paused', { configurable: true, get(this: HTMLMediaElement) { return st(this).paused } })
  Object.defineProperty(proto, 'currentTime', {
    configurable: true,
    get(this: HTMLMediaElement) { return st(this).time },
    set(this: HTMLMediaElement, v: number) { st(this).time = v },
  })
})

afterEach(() => {
  for (const [k, d] of Object.entries(saved)) {
    if (d) Object.defineProperty(proto, k, d)
    else delete (proto as unknown as Record<string, unknown>)[k]
  }
})

const track = (id: string, extra: Partial<PlayableTrack> = {}): PlayableTrack => ({
  id, title: `Bài ${id}`, artistName: 'Sơn Tùng', durationMs: 200_000, isAvailable: true, ...extra,
})

let player: PlayerApi
let auth: AuthContextValue
function Capture() {
  player = usePlayer()
  auth = useAuth()
  return null
}

function setup(routes: Parameters<typeof mockFetch>[0] = { 'GET /api/auth/me': () => json(401) }) {
  const fetchMock = mockFetch(routes)
  const view = renderWithProviders(
    <PlayerProvider>
      <Capture />
      <PreviewLimitModal />
    </PlayerProvider>,
  )
  const audio = () => document.querySelector('audio') as HTMLAudioElement
  return { ...fetchMock, view, audio }
}

/** Play for `seconds` of real time: advance currentTime in 0.25 s steps and fire timeupdate. */
function playFor(audio: HTMLAudioElement, seconds: number) {
  for (let i = 0; i < seconds * 4; i++) {
    if (audio.paused) return
    act(() => {
      audio.currentTime += 0.25
      fireEvent.timeUpdate(audio)
    })
  }
}

const limitDialog = () => screen.queryByRole('dialog', { name: 'Đăng nhập để nghe tiếp' })

describe('PlayerProvider', () => {
  it('Guest_PlaybackStopsAt30Seconds_AndShowsModal', async () => {
    const { audio, calls } = setup()
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('t1')))
    expect(audio().getAttribute('src')).toBe('/api/tracks/t1/stream')
    expect(player.isPlaying).toBe(true)

    playFor(audio(), 29.5)
    expect(audio().paused).toBe(false)
    expect(limitDialog()).toBeNull()

    playFor(audio(), 1)
    expect(audio().paused).toBe(true)
    expect(player.isPlaying).toBe(false)
    expect(audio().currentTime).toBe(0)
    expect(limitDialog()).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Đăng nhập' })).toBeInTheDocument()
    // The player makes no write requests.
    expect(calls.filter((c) => c.key.startsWith('GET') === false)).toHaveLength(0)
  })

  it('Guest_SeekPastPreviewEnd_StillStopsAt30', async () => {
    const { audio } = setup()
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('t1')))
    playFor(audio(), 5)

    // Seek to 100 s without a seeking event: the jump is capped at 1 s of credit.
    act(() => {
      audio().currentTime = 100
      fireEvent.timeUpdate(audio())
    })
    expect(audio().paused).toBe(false)
    // Seek via the player (fires seeking): no credit at all.
    act(() => player.seek(150))
    act(() => {
      fireEvent.seeking(audio())
      fireEvent.timeUpdate(audio())
    })
    expect(audio().paused).toBe(false)
    expect(limitDialog()).toBeNull()

    // 5 + at most 1 already counted; 23.5 more seconds still under 30.
    playFor(audio(), 23.5)
    expect(audio().paused).toBe(false)
    playFor(audio(), 1.5)
    expect(audio().paused).toBe(true)
    expect(limitDialog()).toBeInTheDocument()
  })

  it('Guest_SeekToEndOfPreviewFile_ShowsModal', async () => {
    const { audio } = setup()
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('t1')))
    act(() => {
      audio().currentTime = 30
      fireEvent.ended(audio())
    })
    expect(limitDialog()).toBeInTheDocument()
  })

  it('Guest_ReloadDuringPreview_NextPlayStartsFromPreviewAgain', async () => {
    const first = setup()
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('t1')))
    playFor(first.audio(), 20)
    expect(first.audio().currentTime).toBe(20)
    first.view.unmount() // page reload: all player state is in memory

    const second = setup()
    await waitFor(() => expect(auth.status).toBe('guest'))
    expect(second.audio().getAttribute('src')).toBeNull()
    act(() => player.playTrack(track('t1')))
    expect(second.audio().getAttribute('src')).toBe('/api/tracks/t1/stream')
    expect(second.audio().currentTime).toBe(0)
    playFor(second.audio(), 20) // a carried-over budget would stop at 10
    expect(second.audio().paused).toBe(false)
    playFor(second.audio(), 10.5)
    expect(second.audio().paused).toBe(true)
    expect(limitDialog()).toBeInTheDocument()

    // Pressing play after the limit starts again from 0 with a fresh budget.
    act(() => player.play())
    expect(second.audio().currentTime).toBe(0)
    expect(limitDialog()).toBeNull()
    playFor(second.audio(), 20)
    expect(second.audio().paused).toBe(false)
  })

  it('SignIn_KeepsQueue_ButNotInPlayerHistory', async () => {
    let signedIn = false
    const { audio, calls } = setup({
      'GET /api/auth/me': () => (signedIn ? json(200, { id: 'u1', email: 'a@b.vn', displayName: 'An', role: 'User' }) : json(401)),
      'GET /api/auth/csrf': () => json(200, { token: 'tok' }),
      'POST /api/auth/login': () => { signedIn = true; return json(200, {}) },
    })
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playAlbum([track('a'), track('b'), track('c'), track('d')], 1))
    playFor(audio(), 5)
    expect(player.current?.id).toBe('b')
    expect(player.queue.map((t) => t.id)).toEqual(['c', 'd'])
    const guestSrc = audio().getAttribute('src')

    await act(async () => { await auth.login('a@b.vn', 'secret') })
    await waitFor(() => expect(auth.status).toBe('signedIn'))

    // Queue kept, playback paused and src reset (no Range-splice across identities).
    expect(player.current?.id).toBe('b')
    expect(player.queue.map((t) => t.id)).toEqual(['c', 'd'])
    expect(audio().paused).toBe(true)
    expect(player.isPlaying).toBe(false)
    expect(audio().getAttribute('src')).toBeNull()

    // Guest history is dropped: previous cannot go back to 'a'.
    act(() => player.previous())
    expect(player.current?.id).toBe('b')
    // A URL the old identity never used: Chrome's media cache otherwise replays the guest's preview bytes.
    expect(audio().getAttribute('src')).toMatch(/^\/api\/tracks\/b\/stream\?/)
    expect(audio().getAttribute('src')).not.toBe(guestSrc)
    expect(audio().currentTime).toBe(0)

    // Signed in: no preview limit.
    playFor(audio(), 45)
    expect(audio().paused).toBe(false)
    expect(limitDialog()).toBeNull()

    // Nothing about the queue is written to the account.
    expect(calls.filter((c) => !c.key.startsWith('GET')).map((c) => c.key)).toEqual(['POST /api/auth/login'])
  })

  it('Unavailable_TracksAreNeverPlayed', async () => {
    const { audio } = setup()
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('x', { isAvailable: false })))
    expect(audio().getAttribute('src')).toBeNull()
    expect(player.current).toBeNull()

    act(() => player.playAlbum([track('a'), track('x', { isAvailable: false }), track('c')], 0))
    act(() => player.next())
    expect(player.current?.id).toBe('c')
    act(() => player.previous())
    expect(player.current?.id).toBe('a')

    act(() => player.playAlbum([track('x', { isAvailable: false }), track('c')], 0))
    expect(player.current?.id).toBe('c')
    expect(player.enqueue(track('y', { isAvailable: false }))).toBe(false)
  })

  it('Queue_EnqueueClearAndCapAt200', async () => {
    setup()
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('first')))
    let accepted = 0
    act(() => {
      for (let i = 0; i < 250; i++) if (player.enqueue(track(`q${i}`))) accepted++
    })
    expect(accepted).toBe(199)
    expect(player.queue).toHaveLength(199)
    expect(player.queue[0].id).toBe('q0')

    act(() => player.removeFromQueue(0))
    expect(player.queue[0].id).toBe('q1')

    act(() => player.clearQueue())
    expect(player.queue).toHaveLength(0)
    expect(player.current?.id).toBe('first')

    const many = Array.from({ length: 300 }, (_, i) => track(`m${i}`))
    act(() => player.playAlbum(many, 250))
    expect(player.current?.id).toBe('m250')
    expect(player.queue.length + 1).toBeLessThanOrEqual(200)
  })

  it('Ended_AdvancesToNextTrack', async () => {
    const { audio } = setup()
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playAlbum([track('a', { durationMs: 20_000 }), track('b')], 0))
    act(() => { fireEvent.ended(audio()) })
    expect(player.current?.id).toBe('b')
    expect(audio().getAttribute('src')).toBe('/api/tracks/b/stream')
    expect(limitDialog()).toBeNull()
  })
})

describe('PlayerBar and NowPlayingPanel', () => {
  it('PlayerBar_ShowsProgressVolumeAndControls', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(
      <PlayerProvider>
        <Capture />
        <PlayerBar />
        <NowPlayingPanel />
      </PlayerProvider>,
    )
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playAlbum([track('a', { durationMs: 185_000 }), track('b'), track('c')], 0))
    const audio = document.querySelector('audio') as HTMLAudioElement
    act(() => {
      audio.currentTime = 65
      fireEvent.timeUpdate(audio)
    })
    expect(screen.getByRole('slider', { name: 'Tiến trình' })).toHaveValue('65')
    expect(screen.getByText('1:05')).toHaveClass('duration')
    expect(screen.getAllByText('3:05').length).toBeGreaterThan(0)

    fireEvent.change(screen.getByRole('slider', { name: 'Âm lượng' }), { target: { value: '0.4' } })
    expect(audio.volume).toBeCloseTo(0.4)

    fireEvent.click(screen.getByRole('button', { name: 'Tạm dừng' }))
    expect(audio.paused).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: 'Bài tiếp theo' }))
    expect(player.current?.id).toBe('b')

    expect(screen.getByRole('heading', { name: 'Tiếp theo' })).toBeInTheDocument()
    expect(player.queue.map((t) => t.id)).toEqual(['c'])
    fireEvent.click(screen.getByRole('button', { name: 'Xóa hàng đợi' }))
    expect(player.queue).toHaveLength(0)
  })
})
