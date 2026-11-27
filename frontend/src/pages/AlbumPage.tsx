import { useQuery } from '@tanstack/react-query'
import { fetchAlbum, toPlayable } from '../api/catalog'
import { Link } from '../app/router'
import { Cover } from '../components/Cover'
import { TrackRow } from '../components/TrackRow'
import { usePlayer } from '../player/PlayerContext'

export function AlbumPage({ id }: { id: string }) {
  const player = usePlayer()
  const { data, isPending, isError } = useQuery({ queryKey: ['album', id], queryFn: () => fetchAlbum(id) })
  if (isPending) return <p>Đang tải…</p>
  if (isError) return <p className="msg msg--error" role="alert">Không tìm thấy album.</p>

  const tracks = data.tracks.map(toPlayable)
  const firstPlayable = tracks.findIndex((t) => t.isAvailable)
  return (
    <section>
      <header className="hero">
        <Cover title={data.title} size="lg" />
        <div>
          <p className="eyebrow">Album</p>
          <h1>{data.title}</h1>
          <p>
            <Link href={`/artists/${data.artistId}`}>{data.artistName}</Link>
            {data.releaseYear !== null && ` · ${data.releaseYear}`}
          </p>
          <button className="btn btn--primary" disabled={firstPlayable < 0} onClick={() => player.playAlbum(tracks, firstPlayable)}>
            Phát
          </button>
        </div>
      </header>
      <ol className="plain">
        {tracks.map((t, i) => <TrackRow key={t.id} index={i} track={t} onPlay={() => player.playAlbum(tracks, i)} />)}
      </ol>
    </section>
  )
}
