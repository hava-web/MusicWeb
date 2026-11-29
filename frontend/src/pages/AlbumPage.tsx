import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo } from 'react'
import { addRecentlyPlayed } from './recentlyPlayed'
import { fetchAlbum, fetchSaved, isNotFound, setSaved, toPlayable } from '../api/catalog'
import { Link, navigate } from '../app/router'
import { Cover } from '../components/Cover'
import { formatDuration } from '../components/format'
import { Icon } from '../components/Icon'
import { TrackTable, type TrackMeta } from '../components/TrackTable'
import { AddToPlaylistMenu } from '../components/AddToPlaylistMenu'
import { useAuth } from '../auth/AuthProvider'
import { usePlayer, type PlayableTrack } from '../player/PlayerContext'

function shuffled<T>(items: T[]): T[] {
  const a = [...items]
  for (let i = a.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1))
    ;[a[i], a[j]] = [a[j], a[i]]
  }
  return a
}

export function AlbumPage({ id }: { id: string }) {
  const player = usePlayer()
  const { status } = useAuth()
  const qc = useQueryClient()
  const { data, isPending, isError, error } = useQuery({ queryKey: ['album', id], queryFn: () => fetchAlbum(id) })
  const signedIn = status === 'signedIn'
  const savedKey = ['saved-album', id]
  const saved = useQuery({ queryKey: savedKey, queryFn: () => fetchSaved(id), enabled: signedIn })
  const toggle = useMutation({
    mutationFn: (next: boolean) => setSaved(id, next),
    onSuccess: (_r, next) => qc.setQueryData(savedKey, next),
  })
  useEffect(() => {
    if (data) addRecentlyPlayed({ id: data.id, kind: 'album', title: data.title, subtitle: data.artistName, imageUrl: data.coverUrl ?? null })
  }, [data])
  const tracks: PlayableTrack[] = useMemo(() => (data ? data.tracks.map(toPlayable) : []), [data])
  const meta = useMemo(() => {
    const m: Record<string, TrackMeta> = {}
    for (const t of data?.tracks ?? []) m[t.id] = { coverUrl: t.coverUrl, plays: t.playsCount }
    return m
  }, [data])

  if (isPending) return <div className="skeleton page-skeleton" data-testid="album-skeleton" aria-busy="true" aria-label="Đang tải" />
  if (isError) {
    return <p className="msg msg--error" role="alert">{isNotFound(error) ? 'Không tìm thấy album.' : 'Không tải được album. Thử lại sau.'}</p>
  }

  const firstPlayable = tracks.findIndex((t) => t.isAvailable)
  const totalMs = data.tracks.reduce((s, t) => s + t.durationMs, 0)
  const isSaved = saved.data === true
  const onSave = () => {
    if (status === 'guest') return navigate('/login') // guests never send a request
    if (signedIn) toggle.mutate(!isSaved)
  }
  const onShuffle = () => {
    const playable = tracks.filter((t) => t.isAvailable)
    if (playable.length > 0) player.playAlbum(shuffled(playable), 0)
  }
  return (
    <section>
      <header className="page-hero">
        <Cover title={data.title} size="lg" src={data.coverUrl} />
        <div className="page-hero__body">
          <p className="eyebrow">Album</p>
          <h1 className="page-hero__title">{data.title}</h1>
          <p>
            <Link href={`/artists/${data.artistId}`}>{data.artistName}</Link>
            {data.releaseYear !== null && ` · ${data.releaseYear}`}
            {` · ${data.tracks.length} bài · ${formatDuration(totalMs)}`}
          </p>
        </div>
      </header>
      <div className="actions">
        <button className="play-circle" aria-label="Phát" disabled={firstPlayable < 0} onClick={() => player.playAlbum(tracks, firstPlayable)}>
          <Icon name="play" size={28} />
        </button>
        <button className="btn btn--ghost" disabled={firstPlayable < 0} onClick={onShuffle}>Xáo trộn</button>
        <button className="btn btn--ghost" disabled={status === 'loading' || toggle.isPending} onClick={onSave}>
          {isSaved ? 'Đã lưu' : 'Lưu'}
        </button>
        <button className="icon-btn" type="button" aria-label="Thêm" aria-haspopup="menu"><Icon name="menu" /></button>
      </div>
      {toggle.isError && <p className="msg msg--error" role="alert">Không cập nhật được. Thử lại sau.</p>}
      <TrackTable tracks={tracks} meta={meta} onPlay={(i) => player.playAlbum(tracks, i)}
        actions={signedIn ? (t) => <AddToPlaylistMenu trackId={t.id} /> : undefined} />
    </section>
  )
}
