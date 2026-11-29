import { useQuery } from '@tanstack/react-query'
import { useEffect } from 'react'
import { addRecentlyPlayed } from './recentlyPlayed'
import { fetchAlbum, toPlayable } from '../api/catalog'
import { Link } from '../app/router'
import { Cover } from '../components/Cover'
import { TrackRow } from '../components/TrackRow'
import { AddToPlaylistMenu } from '../components/AddToPlaylistMenu'
import { useAuth } from '../auth/AuthProvider'
import { usePlayer } from '../player/PlayerContext'

export function AlbumPage({ id }: { id: string }) {
  const player = usePlayer()
  const { status } = useAuth()
  const { data, isPending, isError } = useQuery({ queryKey: ['album', id], queryFn: () => fetchAlbum(id) })
  useEffect(() => {
    if (data) addRecentlyPlayed({ id: data.id, kind: 'album', title: data.title, subtitle: data.artistName, imageUrl: data.coverUrl ?? null })
  }, [data])
  if (isPending) return <p>Đang tải…</p>
  if (isError) return <p className="msg msg--error" role="alert">Không tìm thấy album.</p>

  const tracks = data.tracks.map(toPlayable)
  const firstPlayable = tracks.findIndex((t) => t.isAvailable)
  return (
    <section>
      <header className="hero">
        <Cover title={data.title} size="lg" src={data.coverUrl} />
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
        {tracks.map((t, i) => <TrackRow key={t.id} index={i} track={t} onPlay={() => player.playAlbum(tracks, i)}
          actions={status === 'signedIn' ? <AddToPlaylistMenu trackId={t.id} /> : undefined} />)}
      </ol>
    </section>
  )
}
