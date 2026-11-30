import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { addRecentlyPlayed } from './recentlyPlayed'
import { fetchArtist, fetchFollowing, isNotFound, setFollowing, toPlayable } from '../api/catalog'
import { useAuth } from '../auth/AuthProvider'
import { Link, navigate } from '../app/router'
import { Cover } from '../components/Cover'
import { Icon } from '../components/Icon'
import { TrackRow } from '../components/TrackRow'
import { usePlayer } from '../player/PlayerContext'

const TOP_COUNT = 5

export function ArtistPage({ id }: { id: string }) {
  const player = usePlayer()
  const { status } = useAuth()
  const qc = useQueryClient()
  const [showAll, setShowAll] = useState(false)
  const { data, isPending, isError, error } = useQuery({ queryKey: ['artist', id], queryFn: () => fetchArtist(id) })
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
  if (isPending) return <div className="skeleton page-skeleton" data-testid="artist-skeleton" aria-busy="true" aria-label="Đang tải" />
  if (isError) {
    return <p className="msg msg--error" role="alert">{isNotFound(error) ? 'Không tìm thấy nghệ sĩ.' : 'Không tải được nghệ sĩ. Thử lại sau.'}</p>
  }

  const isFollowing = following.data === true
  const onFollow = () => {
    if (status === 'guest') return navigate('/login') // guests never send a request
    if (signedIn) toggle.mutate(!isFollowing)
  }
  const dtoTracks = data.topTracks
  const visible = showAll ? dtoTracks : dtoTracks.slice(0, TOP_COUNT)
  const playable = dtoTracks.map(toPlayable)
  return (
    <section>
      <header className="page-hero">
        <Cover title={data.name} round size="lg" src={data.imageUrl} />
        <div className="page-hero__body">
          {data.isVerified && <span className="badge"><Icon name="note" size={16} />Nghệ sĩ đã xác minh</span>}
          <h1 className="page-hero__title">{data.name}</h1>
        </div>
      </header>
      <div className="actions">
        <button className="play-circle" aria-label="Phát" disabled={playable.length === 0} onClick={() => player.playAlbum(playable, 0)}>
          <Icon name="play" size={28} />
        </button>
        <button className="btn btn--ghost" disabled={status === 'loading' || toggle.isPending} onClick={onFollow}>
          {isFollowing ? 'Đang theo dõi' : 'Theo dõi'}
        </button>
      </div>
      {toggle.isError && <p className="msg msg--error" role="alert">Không cập nhật được. Thử lại sau.</p>}
      {dtoTracks.length > 0 && (
        <section className="artist-section"><h2>Phổ biến</h2>
          <ol className="plain artist-tracks">
            {visible.map((t, i) => (
              <TrackRow key={t.id} index={i} track={playable[i]} showCover coverUrl={t.coverUrl} plays={t.playsCount} queueable
                onPlay={() => player.playAlbum(playable, i)} />
            ))}
          </ol>
          {dtoTracks.length > TOP_COUNT && !showAll && (
            <button className="btn btn--ghost" onClick={() => setShowAll(true)}>Hiển thị thêm</button>
          )}
        </section>
      )}
      {data.albums.length > 0 && (
        <section className="artist-section"><h2>Danh sách album</h2>
          <div className="grid">
            {data.albums.map((a) => (
              <Link key={a.id} className="card" href={`/albums/${a.id}`}>
                <Cover title={a.title} src={a.coverUrl} /><span className="card__title">{a.title}</span>
                <span className="card__sub">{a.releaseYear !== null ? `${a.releaseYear} · Album` : 'Album'}</span>
              </Link>
            ))}
          </div>
        </section>
      )}
      {data.bio && (
        <section className="artist-section"><h2>Giới thiệu</h2>
          <div className="about">{data.bio}</div>
        </section>
      )}
    </section>
  )
}
