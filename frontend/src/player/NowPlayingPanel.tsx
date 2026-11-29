import { useQuery } from '@tanstack/react-query'
import { fetchArtist } from '../api/catalog'
import { Link } from '../app/router'
import { Cover } from '../components/Cover'
import { formatDuration } from '../components/format'
import { HeartButton } from '../components/HeartButton'
import { usePlayer } from './PlayerContext'

function AboutArtist({ artistId }: { artistId: string }) {
  const { data } = useQuery({ queryKey: ['artist', artistId], queryFn: () => fetchArtist(artistId) })
  if (!data) return null
  return (
    <section className="now__about" aria-label="Về nghệ sĩ">
      <h2 className="now__heading">Về nghệ sĩ</h2>
      <Link href={`/artists/${encodeURIComponent(artistId)}`} className="lib-row">
        <Cover title={data.name} round size="sm" src={data.imageUrl ?? null} />
        <span className="lib-row__text"><span className="lib-row__title">{data.name}</span></span>
      </Link>
    </section>
  )
}

export function NowPlayingPanel() {
  const { current, queue, clearQueue, removeFromQueue } = usePlayer()
  return (
    <section className="now" aria-label="Đang phát">
      {current ? (
        <div className="now__current">
          <Cover title={current.title} size="lg" src={current.coverUrl ?? null} />
          <div className="row">
            <div className="now__titles">
              <span className="card__title">{current.title}</span>
              {current.artistId ? (
                <Link className="card__sub" href={`/artists/${encodeURIComponent(current.artistId)}`}>{current.artistName}</Link>
              ) : (
                <span className="card__sub">{current.artistName}</span>
              )}
            </div>
            <HeartButton trackId={current.id} />
          </div>
        </div>
      ) : (
        <p className="card__sub">Chưa phát bài nào.</p>
      )}

      <div className="row now__section">
        <h2 className="now__heading">Tiếp theo</h2>
        <button className="btn btn--ghost btn--sm" onClick={clearQueue} disabled={queue.length === 0}>Xóa hàng đợi</button>
      </div>
      {queue.length === 0 ? (
        <p className="card__sub">Hàng đợi trống.</p>
      ) : (
        <ol className="plain now__list">
          {queue.map((t, i) => (
            <li key={`${i}-${t.id}`} className="track now__item">
              <span className="track__n">{i + 1}</span>
              <span className="track__play">
                <span className="track__title">{t.title}</span>
                <span className="track__artist">{t.artistName}</span>
              </span>
              <span className="now__end">
                <span className="duration">{formatDuration(t.durationMs)}</span>
                <button className="icon-btn icon-btn--sm" aria-label={`Xóa ${t.title} khỏi hàng đợi`} onClick={() => removeFromQueue(i)}>
                  <svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true" focusable="false">
                    <path d="M18.3 5.7 12 12l6.3 6.3-1.4 1.4L10.6 13.4 4.3 19.7 2.9 18.3 9.2 12 2.9 5.7l1.4-1.4 6.3 6.3 6.3-6.3z" fill="currentColor" />
                  </svg>
                </button>
              </span>
            </li>
          ))}
        </ol>
      )}

      {current?.artistId && <AboutArtist artistId={current.artistId} />}
    </section>
  )
}
