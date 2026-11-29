import type { ReactNode } from 'react'
import type { PlayableTrack } from '../player/PlayerContext'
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
          return (
            <tr key={t.id} className={t.isAvailable ? undefined : 'is-unavailable'}>
              <td className="col-n">{i + 1}</td>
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
