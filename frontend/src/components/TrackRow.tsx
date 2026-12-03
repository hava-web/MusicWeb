import type { ReactNode } from 'react'
import { usePlayer, type PlayableTrack } from '../player/PlayerContext'
import { EqualizerBars } from './EqualizerBars'
import { TrackMoreMenu } from './TrackMoreMenu'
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
  /** When set, a plays column is shown before the duration. */
  plays?: number
  /** Show the "more" menu with "Thêm vào hàng đợi". */
  queueable?: boolean
}

export function TrackRow({ index, track, onPlay, actions, coverUrl = null, showCover = false, albumTitle = null, plays, queueable = false }: Props) {
  const ok = track.isAvailable
  const { current, isPlaying } = usePlayer()
  const active = current?.id === track.id
  const extra = queueable ? <span className="track__actions">{actions}<TrackMoreMenu track={track} /></span> : actions
  return (
    <li className={`track${extra ? ' track--actions' : ''}${showCover ? ' track--cover' : ''}${plays !== undefined ? ' track--plays' : ''}${ok ? '' : ' track--unavailable'}${active ? ' track--active' : ''}`}>
      <span className="track__n">
        {active ? <><EqualizerBars playing={isPlaying} /><span className="sr-only">Đang phát</span></> : index + 1}
      </span>
      {showCover && <Cover title={track.title} size="sm" src={coverUrl} />}
      <button className="track__play" disabled={!ok} onClick={() => ok && onPlay()} aria-label={`Phát ${track.title}`}>
        <span className="track__title">{track.title}</span>
        <span className="track__artist">{albumTitle ? `${track.artistName} · ${albumTitle}` : track.artistName}</span>
      </button>
      {plays !== undefined && <span className="track__plays">{plays.toLocaleString('vi-VN')}</span>}
      <span className="duration">{formatDuration(track.durationMs)}</span>
      {extra}
    </li>
  )
}
