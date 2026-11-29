import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useAuth, type AuthContextValue } from '../auth/AuthProvider'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { usePlayer, type PlayableTrack, type PlayerApi } from './PlayerContext'
import { PlayerProvider } from './PlayerProvider'
import { PlayerBar } from './PlayerBar'
import { NowPlayingPanel } from './NowPlayingPanel'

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
  window.history.pushState(null, '', '/')
  for (const k of ['play', 'pause', 'load', 'paused', 'currentTime']) saved[k] = Object.getOwnPropertyDescriptor(proto, k)
  Object.defineProperty(proto, 'play', { configurable: true, value: vi.fn(function (this: HTMLMediaElement) {
    st(this).paused = false; this.dispatchEvent(new Event('play')); return Promise.resolve()
  }) })
  Object.defineProperty(proto, 'pause', { configurable: true, value: vi.fn(function (this: HTMLMediaElement) {
    if (!st(this).paused) { st(this).paused = true; this.dispatchEvent(new Event('pause')) }
  }) })
  Object.defineProperty(proto, 'load', { configurable: true, value: vi.fn() })
  Object.defineProperty(proto, 'paused', { configurable: true, get(this: HTMLMediaElement) { return st(this).paused } })
  Object.defineProperty(proto, 'currentTime', { configurable: true,
    get(this: HTMLMediaElement) { return st(this).time }, set(this: HTMLMediaElement, v: number) { st(this).time = v } })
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
const me = { id: '1', email: 'a@b.c', displayName: 'Lan Anh', role: 'user' }

let player: PlayerApi
let auth: AuthContextValue
function Capture() { player = usePlayer(); auth = useAuth(); return null }

function setup(user: typeof me | null, routes: Parameters<typeof mockFetch>[0] = {}) {
  const f = mockFetch({ 'GET /api/auth/me': () => (user ? json(200, user) : json(401)), 'GET /api/auth/csrf': () => json(200, { token: 't' }), ...routes })
  renderWithProviders(<PlayerProvider><Capture /><PlayerBar /><NowPlayingPanel /></PlayerProvider>)
  const audio = () => document.querySelector('audio') as HTMLAudioElement
  return { ...f, audio }
}
function playFor(audio: HTMLAudioElement, seconds: number) {
  for (let i = 0; i < seconds * 4; i++) {
    if (audio.paused) return
    act(() => { audio.currentTime += 0.25; fireEvent.timeUpdate(audio) })
  }
}
const ids = (l: PlayableTrack[]) => l.map((t) => t.id)

describe('F5 player', () => {
  it('Repeat_CyclesOffAllOne', async () => {
    setup(null)
    const btn = () => screen.getByRole('button', { name: /^Lặp lại/ })
    expect(btn()).toHaveAttribute('aria-label', 'Lặp lại: tắt')
    await userEvent.click(btn())
    expect(btn()).toHaveAttribute('aria-label', 'Lặp lại tất cả')
    await userEvent.click(btn())
    expect(btn()).toHaveAttribute('aria-label', 'Lặp lại một bài')
    expect(btn()).toHaveAttribute('aria-pressed', 'true')
    await userEvent.click(btn())
    expect(btn()).toHaveAttribute('aria-label', 'Lặp lại: tắt')
    expect(btn()).toHaveAttribute('aria-pressed', 'false')
  })

  it('RepeatOne_LoopsCurrent_RepeatAll_WrapsToStart', async () => {
    const { audio } = setup(me)
    await waitFor(() => expect(auth.status).toBe('signedIn'))
    act(() => player.playAlbum([track('a'), track('b')], 1))
    act(() => player.cycleRepeat()) // all
    act(() => { fireEvent.ended(audio()) })
    expect(player.current?.id).toBe('a')
    act(() => player.cycleRepeat()) // one
    act(() => { fireEvent.ended(audio()) })
    expect(player.current?.id).toBe('a')
    expect(audio().paused).toBe(false)
  })

  it('Shuffle_KeepsSameSetAndCurrent', async () => {
    setup(null)
    await waitFor(() => expect(auth.status).toBe('guest'))
    const list = Array.from({ length: 30 }, (_, i) => track(`t${i}`))
    act(() => player.playAlbum(list, 0))
    const before = ids(player.queue)
    await userEvent.click(screen.getByRole('button', { name: 'Xáo trộn' }))
    expect(screen.getByRole('button', { name: 'Xáo trộn' })).toHaveAttribute('aria-pressed', 'true')
    expect(player.current?.id).toBe('t0')
    expect([...ids(player.queue)].sort()).toEqual([...before].sort())
    expect(ids(player.queue)).not.toEqual(before)
  })

  it('Queue_CapsAt200', async () => {
    setup(null)
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playAlbum([track('c0')], 0))
    let last = true
    for (let i = 1; i <= 205; i++) act(() => { last = player.enqueue(track(`c${i}`)) })
    expect(last).toBe(false)
    expect(player.queue.length + 1).toBe(200)
  })

  it('Plays_PostedOnceAfter30SecondsForSignedIn', async () => {
    const { audio, calls } = setup(me, { 'POST /api/tracks/t1/plays': () => json(204) })
    await waitFor(() => expect(auth.status).toBe('signedIn'))
    act(() => player.playTrack(track('t1')))
    playFor(audio(), 29)
    expect(calls.some((c) => c.key.includes('/plays'))).toBe(false)
    playFor(audio(), 5)
    await waitFor(() => expect(calls.filter((c) => c.key === 'POST /api/tracks/t1/plays')).toHaveLength(1))
    playFor(audio(), 10)
    expect(calls.filter((c) => c.key.includes('/plays'))).toHaveLength(1)
  })

  it('Plays_ErrorsIgnored', async () => {
    const { audio, calls } = setup(me, { 'POST /api/tracks/t1/plays': () => json(500) })
    await waitFor(() => expect(auth.status).toBe('signedIn'))
    act(() => player.playTrack(track('t1')))
    playFor(audio(), 31)
    await waitFor(() => expect(calls.some((c) => c.key.includes('/plays'))).toBe(true))
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('Plays_NotPostedForGuest', async () => {
    const { audio, calls } = setup(null)
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('t1')))
    playFor(audio(), 29)
    expect(calls.some((c) => c.key.includes('/plays'))).toBe(false)
  })

  it('Heart_SignedIn_PutThenDelete', async () => {
    let liked = false
    const { calls } = setup(me, {
      'GET /api/me/liked/t1': () => json(200, { active: liked }),
      'PUT /api/me/liked/t1': () => { liked = true; return json(204) },
      'DELETE /api/me/liked/t1': () => { liked = false; return json(204) },
      'GET /api/me/liked': () => json(200, []),
    })
    await waitFor(() => expect(auth.status).toBe('signedIn'))
    act(() => player.playTrack(track('t1')))
    const heart = () => screen.getAllByRole('button', { name: 'Thích' })[0]
    await waitFor(() => expect(calls.some((c) => c.key === 'GET /api/me/liked/t1')).toBe(true))
    expect(heart()).toHaveAttribute('aria-pressed', 'false')
    await userEvent.click(heart())
    await waitFor(() => expect(heart()).toHaveAttribute('aria-pressed', 'true'))
    expect(calls.some((c) => c.key === 'PUT /api/me/liked/t1')).toBe(true)
    await userEvent.click(heart())
    await waitFor(() => expect(heart()).toHaveAttribute('aria-pressed', 'false'))
    expect(calls.some((c) => c.key === 'DELETE /api/me/liked/t1')).toBe(true)
  })

  it('Heart_Guest_GoesToLogin_NoRequest', async () => {
    const { calls } = setup(null)
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('t1')))
    await userEvent.click(screen.getAllByRole('button', { name: 'Thích' })[0])
    expect(window.location.pathname).toBe('/login')
    expect(calls.filter((c) => c.key.includes('/liked'))).toHaveLength(0)
  })

  it('NowPlaying_ShowsArtistLinkAndAboutCard', async () => {
    setup(null, { 'GET /api/artists/ar1': () => json(200, { id: 'ar1', name: 'Sơn Tùng', bio: null, imageUrl: null, topTracks: [], albums: [] }) })
    await waitFor(() => expect(auth.status).toBe('guest'))
    act(() => player.playTrack(track('t1', { artistId: 'ar1' })))
    const about = await screen.findByRole('region', { name: 'Về nghệ sĩ' })
    expect(about.querySelector('a')).toHaveAttribute('href', '/artists/ar1')
    expect(screen.getAllByRole('link', { name: 'Sơn Tùng' })[0]).toHaveAttribute('href', '/artists/ar1')
  })
})
