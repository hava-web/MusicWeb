import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { apiFetch } from '../auth/api'
import { MAX_QUEUE, PLAY_REPORT_SECONDS, PREVIEW_SECONDS, PlayerContext, type PlayableTrack, type PlayerApi, type RepeatMode } from './PlayerContext'

type Queue = { items: PlayableTrack[]; index: number }
const EMPTY_QUEUE: Queue = { items: [], index: -1 }

/** Longest credit one timeupdate can add to the played-time count, so a seek cannot inflate it. */
const MAX_TICK_SECONDS = 1
/** `previous` restarts the current track when it has played longer than this. */
const RESTART_THRESHOLD = 3

/**
 * `epoch` counts sign-in / sign-out changes. Chrome's media cache keys on the URL and replays bytes it
 * already holds (here: the guest's 30-second preview) even with no-store, so each identity gets its own
 * URL. The server ignores the query value.
 */
const streamUrl = (id: string, epoch: number) =>
  `/api/tracks/${encodeURIComponent(id)}/stream${epoch === 0 ? '' : `?s=${epoch}`}`

/** Index of the first available track from `from` stepping by `step`, or -1. */
function findAvailable(items: PlayableTrack[], from: number, step: 1 | -1): number {
  for (let i = from; i >= 0 && i < items.length; i += step) if (items[i].isAvailable) return i
  return -1
}

function shuffled<T>(list: T[]): T[] {
  const a = [...list]
  for (let i = a.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1))
    ;[a[i], a[j]] = [a[j], a[i]]
  }
  return a
}

const wideScreen = () => typeof window.matchMedia === 'function' && window.matchMedia('(min-width: 1280px)').matches

/**
 * Owns the app's single HTMLAudioElement and the in-memory queue.
 *
 * Guest preview limit (UI only; the server already serves guests a 30-second file): the provider
 * counts PLAYED time, not position. Each timeupdate while playing adds the positive position delta,
 * capped at 1 s; seeking resets the reference point. At 30 s played the track is paused, rewound
 * and the "Đăng nhập để nghe tiếp" modal opens. Loading a track (or a reload) starts a fresh budget.
 */
export function PlayerProvider({ children }: { children: ReactNode }) {
  const { status } = useAuth()
  const isGuest = status !== 'signedIn'

  const audioRef = useRef<HTMLAudioElement>(null)
  const queueRef = useRef<Queue>(EMPTY_QUEUE)
  const [queueState, setQueueState] = useState<Queue>(EMPTY_QUEUE)
  const [isPlaying, setIsPlaying] = useState(false)
  const [position, setPosition] = useState(0)
  const [duration, setDuration] = useState<number | null>(null)
  const [volume, setVolumeState] = useState(1)
  const [previewLimitReached, setPreviewLimit] = useState(false)
  const [queueOpen, setQueueOpen] = useState(wideScreen)
  const [shuffle, setShuffle] = useState(false)
  const [repeat, setRepeat] = useState<RepeatMode>('off')

  const guestRef = useRef(isGuest)
  const repeatRef = useRef<RepeatMode>('off')
  const shuffleRef = useRef(false)
  const reported = useRef(false) // the loaded play has been reported to the server
  const loadedId = useRef<string | null>(null) // track whose stream is in the audio element
  const playing = useRef(false)
  const played = useRef(0) // seconds actually played of the loaded track
  const lastTime = useRef<number | null>(null) // reference position for the next delta
  const authEpoch = useRef(0) // bumped on every sign-in or sign-out (see streamUrl)

  const actions = useMemo(() => {
    const audio = () => audioRef.current
    const commit = (q: Queue) => {
      queueRef.current = q
      setQueueState(q)
    }

    /** Load a track from 0 with a fresh preview budget, then play. */
    const start = (track: PlayableTrack) => {
      const a = audio()
      if (!a || !track.isAvailable) return
      loadedId.current = track.id
      played.current = 0
      reported.current = false
      lastTime.current = null
      a.src = streamUrl(track.id, authEpoch.current)
      try { a.currentTime = 0 } catch { /* not seekable yet: a new src starts at 0 anyway */ }
      setPosition(0)
      setDuration(track.durationMs === null ? null : track.durationMs / 1000)
      setPreviewLimit(false)
      void a.play()?.catch(() => undefined)
    }

    const goTo = (items: PlayableTrack[], index: number) => {
      commit({ items, index })
      start(items[index])
    }

    const stopAtLimit = () => {
      const a = audio()
      a?.pause()
      if (a) a.currentTime = 0
      loadedId.current = null // the next play reloads from 0
      playing.current = false // the pause event may arrive later; stop counting now
      setIsPlaying(false)
      played.current = 0
      lastTime.current = null
      setPosition(0)
      setPreviewLimit(true)
    }

    const resetForAuthChange = () => {
      authEpoch.current += 1
      const a = audio()
      if (a) {
        a.pause()
        a.removeAttribute('src')
        a.load() // abort the old identity's stream; a fresh request is made on the next play
      }
      loadedId.current = null
      playing.current = false
      played.current = 0
      lastTime.current = null
      setIsPlaying(false)
      setPosition(0)
      setPreviewLimit(false)
      const { items, index } = queueRef.current
      if (index > 0) commit({ items: items.slice(index), index: 0 }) // keep current + Up Next, drop history
    }

    const openPanelOnWideScreen = () => { if (wideScreen()) setQueueOpen(true) }

    const api = {
      playTrack(track: PlayableTrack) {
        if (!track.isAvailable) return
        const { items, index } = queueRef.current
        const list = [...items.slice(0, index + 1), track, ...items.slice(index + 1)]
        let at = index + 1
        while (list.length > MAX_QUEUE && at > 0) { list.shift(); at-- }
        if (list.length > MAX_QUEUE) list.length = MAX_QUEUE
        goTo(list, at)
        openPanelOnWideScreen()
      },
      playAlbum(tracks: PlayableTrack[], startIndex: number) {
        const first = findAvailable(tracks, Math.max(0, startIndex), 1)
        if (first < 0) return
        const begin = tracks.length > MAX_QUEUE ? Math.min(first, tracks.length - MAX_QUEUE) : 0
        goTo(tracks.slice(begin, begin + MAX_QUEUE), first - begin)
        openPanelOnWideScreen()
      },
      play() {
        const { items, index } = queueRef.current
        const current = items[index]
        if (!current) {
          const i = findAvailable(items, 0, 1)
          if (i >= 0) goTo(items, i)
          return
        }
        if (loadedId.current !== current.id) start(current)
        else void audio()?.play()?.catch(() => undefined)
      },
      pause() {
        audio()?.pause()
      },
      next() {
        const { items, index } = queueRef.current
        const i = findAvailable(items, index + 1, 1)
        if (i >= 0) goTo(items, i)
        else if (repeatRef.current === 'all' && findAvailable(items, 0, 1) >= 0) goTo(items, findAvailable(items, 0, 1))
        else audio()?.pause()
      },
      previous() {
        const { items, index } = queueRef.current
        const a = audio()
        const current = items[index]
        const i = findAvailable(items, index - 1, -1)
        if (current && (i < 0 || (a && loadedId.current === current.id && a.currentTime > RESTART_THRESHOLD))) start(current)
        else if (i >= 0) goTo(items, i)
      },
      seek(seconds: number) {
        const a = audio()
        if (!a || !Number.isFinite(seconds)) return
        a.currentTime = Math.max(0, seconds)
        lastTime.current = playing.current ? a.currentTime : null // a seek earns no played time
        setPosition(a.currentTime)
      },
      setVolume(v: number) {
        const value = Math.min(1, Math.max(0, Number.isFinite(v) ? v : 1))
        const a = audio()
        if (a) a.volume = value
        setVolumeState(value)
      },
      enqueue(track: PlayableTrack) {
        if (!track.isAvailable) return false
        const { items, index } = queueRef.current
        const list = [...items]
        let at = index
        if (list.length >= MAX_QUEUE && at > 0) { list.shift(); at-- } // drop the oldest history item first
        if (list.length >= MAX_QUEUE) return false
        list.push(track)
        commit({ items: list, index: at })
        return true
      },
      removeFromQueue(upNextIndex: number) {
        const { items, index } = queueRef.current
        const abs = index + 1 + upNextIndex
        if (upNextIndex < 0 || abs >= items.length) return
        commit({ items: [...items.slice(0, abs), ...items.slice(abs + 1)], index })
      },
      clearQueue() {
        const { items, index } = queueRef.current
        commit({ items: items.slice(0, index + 1), index })
      },
      toggleShuffle() {
        const on = !shuffleRef.current
        shuffleRef.current = on
        setShuffle(on)
        if (!on) return
        const { items, index } = queueRef.current
        commit({ items: [...items.slice(0, index + 1), ...shuffled(items.slice(index + 1))], index })
      },
      cycleRepeat() {
        const next: RepeatMode = repeatRef.current === 'off' ? 'all' : repeatRef.current === 'all' ? 'one' : 'off'
        repeatRef.current = next
        setRepeat(next)
      },
      dismissPreviewLimit() { setPreviewLimit(false) },
      toggleQueue() { setQueueOpen((v) => !v) },
    }
    /** Report a play once. Errors are ignored: the count is best effort and has no user-visible copy. */
    const reportPlay = () => {
      const id = loadedId.current
      if (!id || reported.current) return
      reported.current = true
      void apiFetch(`/api/tracks/${encodeURIComponent(id)}/plays`, { method: 'POST', ignore401: true }).catch(() => undefined)
    }
    return { api, stopAtLimit, resetForAuthChange, reportPlay, restart: start }
  }, [])

  // Sign-in or sign-out: pause and drop the src so no Range request splices two identities' streams.
  useEffect(() => {
    if (guestRef.current === isGuest) return
    guestRef.current = isGuest
    actions.resetForAuthChange()
  }, [isGuest, actions])

  useEffect(() => {
    const a = audioRef.current
    if (!a) return
    const onPlay = () => {
      playing.current = true
      lastTime.current = a.currentTime
      setIsPlaying(true)
    }
    const onPause = () => {
      playing.current = false
      lastTime.current = null
      setIsPlaying(false)
    }
    const onSeeking = () => { lastTime.current = playing.current ? a.currentTime : null }
    const onTime = () => {
      const t = a.currentTime
      setPosition(t)
      if (!playing.current) return
      if (lastTime.current !== null) {
        const delta = t - lastTime.current
        if (delta > 0) played.current += Math.min(delta, MAX_TICK_SECONDS)
      }
      lastTime.current = t
      if (guestRef.current && played.current >= PREVIEW_SECONDS) actions.stopAtLimit()
      else if (!guestRef.current && played.current >= PLAY_REPORT_SECONDS) actions.reportPlay()
    }
    const onEnded = () => {
      onPause()
      const { items, index } = queueRef.current
      const current = items[index]
      // A guest reaching the end of a longer track has reached the end of its 30-second preview file.
      if (guestRef.current && current && (current.durationMs ?? 0) > PREVIEW_SECONDS * 1000) actions.stopAtLimit()
      else if (repeatRef.current === 'one' && current && current.isAvailable) actions.restart(current)
      else actions.api.next()
    }
    const onDuration = () => { if (Number.isFinite(a.duration) && a.duration > 0) setDuration(a.duration) }
    const events: [string, () => void][] = [
      ['play', onPlay], ['pause', onPause], ['seeking', onSeeking], ['seeked', onSeeking],
      ['timeupdate', onTime], ['ended', onEnded], ['loadedmetadata', onDuration], ['durationchange', onDuration],
    ]
    for (const [name, fn] of events) a.addEventListener(name, fn)
    return () => { for (const [name, fn] of events) a.removeEventListener(name, fn) }
  }, [actions])

  const { items, index } = queueState
  const value = useMemo<PlayerApi>(
    () => ({
      ...actions.api,
      current: items[index] ?? null,
      queue: items.slice(index + 1),
      isPlaying, position, duration, volume, previewLimitReached, queueOpen, shuffle, repeat,
    }),
    [actions, items, index, isPlaying, position, duration, volume, previewLimitReached, queueOpen, shuffle, repeat],
  )

  return (
    <PlayerContext.Provider value={value}>
      <audio ref={audioRef} preload="none" hidden />
      {children}
    </PlayerContext.Provider>
  )
}
