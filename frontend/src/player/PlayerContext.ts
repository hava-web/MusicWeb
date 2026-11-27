import { createContext, useContext } from 'react'

export type PlayableTrack = {
  id: string
  title: string
  artistName: string
  durationMs: number | null
  isAvailable: boolean
}

export type PlayerApi = {
  playTrack(track: PlayableTrack): void
  playAlbum(tracks: PlayableTrack[], startIndex: number): void
}

/** Contract for Task 13. The default is a no-op; Task 13 supplies the real provider. */
const noop: PlayerApi = { playTrack() {}, playAlbum() {} }

export const PlayerContext = createContext<PlayerApi>(noop)

export function usePlayer(): PlayerApi {
  return useContext(PlayerContext)
}
