import type { ReactNode } from 'react'
import type { PlayableTrack } from '../player/PlayerContext'
import { Cover } from './Cover'
import { formatDuration } from './format'

type Props = {
  index: number
  track: PlayableTrack
  onPlay: () => void
  actions?: ReactNode
  /** Optional artwork; when `showCover` is set a placeholder is drawn if there is no image. */
  coverUrl?: string | null
  showCover?: boolean
  albumTitle?: string | null
}

export function TrackRow({ index, track, onPlay, actions, coverUrl = null, showCover = false, albumTitle = null }: Props) {
  const ok = track.isAvailable
  return (
    <li className={`track${actions ? ' track--actions' : ''}${showCover ? ' track--cover' : ''}${ok ? '' : ' track--unavailable'}`}>
      <span className="track__n">{index + 1}</span>
      {showCover && <Cover title={track.title} size="sm" src={coverUrl} />}
      <button className="track__play" disabled={!ok} onClick={() => ok && onPlay()} aria-label={`Phát ${track.title}`}>
        <span className="track__title">{track.title}</span>
        <span className="track__artist">{albumTitle ? `${track.artistName} · ${albumTitle}` : track.artistName}</span>
      </button>
      <span className="duration">{formatDuration(track.durationMs)}</span>
      {actions}
    </li>
  )
}
