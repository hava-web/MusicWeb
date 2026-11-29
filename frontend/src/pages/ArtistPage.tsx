import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import { addRecentlyPlayed } from './recentlyPlayed'
import { fetchArtist, fetchFollowing, setFollowing, toPlayable } from '../api/catalog'
import { useAuth } from '../auth/AuthProvider'
import { Link, navigate } from '../app/router'
import { Cover } from '../components/Cover'
import { TrackRow } from '../components/TrackRow'
import { usePlayer } from '../player/PlayerContext'

export function ArtistPage({ id }: { id: string }) {
  const player = usePlayer()
  const { status } = useAuth()
  const qc = useQueryClient()
  const { data, isPending, isError } = useQuery({ queryKey: ['artist', id], queryFn: () => fetchArtist(id) })
  const signedIn = status === 'signedIn'
  const followKey = ['following', id]
  const following = useQuery({ queryKey: followKey, queryFn: () => fetchFollowing(id), enabled: signedIn })
  const toggle = useMutation({
    mutationFn: (next: boolean) => setFollowing(id, next),
    onSuccess: (_r, next) => qc.setQueryData(followKey, next),
  })

  useEffect(() => {
    if (data) addRecentlyPlayed({ id: data.id, kind: 'artist', title: data.name, subtitle: '', imageUrl: data.imageUrl ?? null })
  }, [data])
  if (isPending) return <p>Đang tải…</p>
  if (isError) return <p className="msg msg--error" role="alert">Không tìm thấy nghệ sĩ.</p>

  const isFollowing = following.data === true
  const onFollow = () => {
    if (status === 'guest') return navigate('/login') // guests never send a request
    if (signedIn) toggle.mutate(!isFollowing)
  }
  const top = data.topTracks.map(toPlayable)
  return (
    <section>
      <header className="hero">
        <Cover title={data.name} round size="lg" src={data.imageUrl} />
        <div>
          <h1>{data.name}</h1>
          <button className="btn btn--ghost" disabled={status === 'loading' || toggle.isPending} onClick={onFollow}>
            {isFollowing ? 'Đang theo dõi' : 'Theo dõi'}
          </button>
          {toggle.isError && <p className="msg msg--error" role="alert">Không cập nhật được. Thử lại sau.</p>}
        </div>
      </header>
      {data.bio && <p>{data.bio}</p>}
      {top.length > 0 && (
        <section><h2>Phổ biến</h2>
          <ol className="plain">{top.map((t, i) => <TrackRow key={t.id} index={i} track={t} onPlay={() => player.playTrack(t)} />)}</ol>
        </section>
      )}
      {data.albums.length > 0 && (
        <section><h2>Danh sách album</h2>
          <div className="shelf__row">
            {data.albums.map((a) => (
              <Link key={a.id} className="card" href={`/albums/${a.id}`}>
                <Cover title={a.title} /><span className="card__title">{a.title}</span>
                {a.releaseYear !== null && <span className="card__sub">{a.releaseYear}</span>}
              </Link>
            ))}
          </div>
        </section>
      )}
    </section>
  )
}
