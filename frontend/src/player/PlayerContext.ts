import { createContext, useContext } from 'react'

export type PlayableTrack = {
  id: string
  title: string
  artistName: string
  durationMs: number | null
  isAvailable: boolean
  artistId?: string
  coverUrl?: string | null
}

export type RepeatMode = 'off' | 'all' | 'one'

export type PlayerApi = {
  /** Play one track now (inserted after the current one). No-op for an unavailable track. */
  playTrack(track: PlayableTrack): void
  /** Replace the queue with `tracks` and start at `startIndex` (or the next available track). */
  playAlbum(tracks: PlayableTrack[], startIndex: number): void

  current: PlayableTrack | null
  /** Up Next: the tracks after the current one. */
  queue: PlayableTrack[]
  isPlaying: boolean
  /** Seconds. */
  position: number
  /** Seconds, or null when unknown. */
  duration: number | null
  /** 0–1. */
  volume: number

  play(): void
  pause(): void
  next(): void
  previous(): void
  seek(seconds: number): void
  setVolume(volume: number): void
  /** Add to the end of Up Next. Returns false for an unavailable track or a full queue. */
  enqueue(track: PlayableTrack): boolean
  /** Remove the item at `index` of `queue` (Up Next). */
  removeFromQueue(index: number): void
  /** Empty Up Next; the current track stays. */
  clearQueue(): void

  shuffle: boolean
  /** Turn shuffle on (randomises the order of Up Next in memory) or off (order is kept). */
  toggleShuffle(): void
  repeat: RepeatMode
  /** off -> all -> one -> off. */
  cycleRepeat(): void

  previewLimitReached: boolean
  dismissPreviewLimit(): void
  queueOpen: boolean
  toggleQueue(): void
}

export const MAX_QUEUE = 200
export const PREVIEW_SECONDS = 30
/** Played seconds after which a signed-in user's play is reported once. */
export const PLAY_REPORT_SECONDS = 30

/** Default when no provider is mounted (page tests): everything is a no-op. */
const noop: PlayerApi = {
  playTrack() {}, playAlbum() {},
  current: null, queue: [], isPlaying: false, position: 0, duration: null, volume: 1,
  play() {}, pause() {}, next() {}, previous() {}, seek() {}, setVolume() {},
  enqueue: () => false, removeFromQueue() {}, clearQueue() {},
  shuffle: false, toggleShuffle() {}, repeat: 'off', cycleRepeat() {},
  previewLimitReached: false, dismissPreviewLimit() {},
  queueOpen: false, toggleQueue() {},
}

export const PlayerContext = createContext<PlayerApi>(noop)

export function usePlayer(): PlayerApi {
  return useContext(PlayerContext)
}
