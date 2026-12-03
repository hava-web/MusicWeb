import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { fetchLiked, GENERIC_COPY, unlikeTrack, type LikedTrack } from '../api/library'
import { TrackNumber } from '../components/EqualizerBars'
import { TrackMoreMenu } from '../components/TrackMoreMenu'
import { formatDuration } from '../components/format'
import { useRequireSignedIn } from '../library/useRequireSignedIn'
import { usePlayer, type PlayableTrack } from '../player/PlayerContext'

const toPlayable = (t: LikedTrack): PlayableTrack => ({
  id: t.id, title: t.title ?? 'Không khả dụng', artistName: t.artistName ?? '', durationMs: t.durationMs, isAvailable: t.isAvailable,
})

export function LikedSongsPage() {
  const { signedIn, loading } = useRequireSignedIn()
  const player = usePlayer()
  const qc = useQueryClient()
  const [error, setError] = useState<string | null>(null)
  const { data, isPending, isError } = useQuery({ queryKey: ['liked'], queryFn: fetchLiked, enabled: signedIn })
  if (loading || !signedIn) return null
  if (isPending) return <p>Đang tải…</p>
  if (isError) return <p className="msg msg--error" role="alert">{GENERIC_COPY}</p>

  const tracks = data.map(toPlayable)
  const unlike = async (id: string) => {
    const r = await unlikeTrack(id)
    if (r.status === 204) { setError(null); await qc.invalidateQueries({ queryKey: ['liked'] }) }
    else setError(GENERIC_COPY)
  }
  return (
    <section>
      <h1>Bài hát đã thích</h1>
      {error && <p className="msg msg--error" role="alert">{error}</p>}
      {data.length === 0 && <p>Bạn chưa thích bài hát nào.</p>}
      <ol className="plain">
        {tracks.map((t, i) => (
          <li key={t.id} className={`track track--actions${t.isAvailable ? '' : ' track--unavailable'}${player.current?.id === t.id ? ' track--active' : ''}`}>
            <TrackNumber trackId={t.id} index={i} />
            <button className="track__play" disabled={!t.isAvailable} aria-label={`Phát ${t.title}`}
              onClick={() => t.isAvailable && player.playAlbum(tracks, i)}>
              <span className="track__title">{t.title}</span>
              {t.isAvailable ? <span className="track__artist">{t.artistName}</span> : <span className="track__artist">Không khả dụng</span>}
            </button>
            <span className="duration">{t.isAvailable ? formatDuration(t.durationMs) : ''}</span>
            <span className="track__actions">
              <TrackMoreMenu track={t} extraItems={[{ label: 'Bỏ thích', onSelect: () => void unlike(t.id) }]} />
            </span>
          </li>
        ))}
      </ol>
    </section>
  )
}
