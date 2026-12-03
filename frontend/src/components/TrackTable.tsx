import type { ReactNode } from 'react'
import { usePlayer, type PlayableTrack } from '../player/PlayerContext'
import { EqualizerBars } from './EqualizerBars'
import { TrackMoreMenu } from './TrackMoreMenu'
import { Cover } from './Cover'
import { formatDuration } from './format'

export type TrackMeta = { coverUrl?: string | null; plays?: number }

type Props = {
  tracks: PlayableTrack[]
  /** Per-track artwork and plays, keyed by track id. */
  meta: Record<string, TrackMeta>
  onPlay: (index: number) => void
  actions?: (track: PlayableTrack) => ReactNode
}

export function TrackTable({ tracks, meta, onPlay, actions }: Props) {
  const { current, isPlaying } = usePlayer()
  return (
    <table className="track-table">
      <thead>
        <tr>
          <th scope="col" className="col-n">#</th>
          <th scope="col">Tiêu đề</th>
          <th scope="col" className="col-plays">Lượt nghe</th>
          <th scope="col" className="col-dur">Thời lượng</th>
          <th scope="col" className="col-act"><span className="sr-only">Thao tác</span></th>
        </tr>
      </thead>
      <tbody>
        {tracks.map((t, i) => {
          const m = meta[t.id] ?? {}
          const active = current?.id === t.id
          const cls = [t.isAvailable ? '' : 'is-unavailable', active ? 'is-active' : ''].filter(Boolean).join(' ')
          return (
            <tr key={t.id} className={cls || undefined}>
              <td className="col-n">{active ? <><EqualizerBars playing={isPlaying} /><span className="sr-only">Đang phát</span></> : i + 1}</td>
              <td>
                <div className="track-table__title">
                  <Cover title={t.title} size="sm" src={m.coverUrl ?? null} />
                  <button className="track-table__btn" disabled={!t.isAvailable} aria-label={`Phát ${t.title}`}
                    onClick={() => t.isAvailable && onPlay(i)}>
                    <span>{t.title}</span>
                    <span className="track__artist">{t.artistName}</span>
                  </button>
                </div>
              </td>
              <td className="col-plays">{m.plays === undefined ? '' : m.plays.toLocaleString('vi-VN')}</td>
              <td className="col-dur"><span className="duration">{formatDuration(t.durationMs)}</span></td>
              <td className="col-act"><span className="track__actions">{actions?.(t)}<TrackMoreMenu track={t} /></span></td>
            </tr>
          )
        })}
      </tbody>
    </table>
  )
}
