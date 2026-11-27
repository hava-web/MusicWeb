import type { PlayableTrack } from '../player/PlayerContext'
import { formatDuration } from './format'

type Props = { index: number; track: PlayableTrack; onPlay: () => void }

export function TrackRow({ index, track, onPlay }: Props) {
  const ok = track.isAvailable
  return (
    <li className={`track${ok ? '' : ' track--unavailable'}`}>
      <span className="track__n">{index + 1}</span>
      <button className="track__play" disabled={!ok} onClick={() => ok && onPlay()} aria-label={`Phát ${track.title}`}>
        <span className="track__title">{track.title}</span>
        <span className="track__artist">{track.artistName}</span>
      </button>
      <span className="duration">{formatDuration(track.durationMs)}</span>
    </li>
  )
}
