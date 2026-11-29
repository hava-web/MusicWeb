import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { fetchGenres, fetchGenreTracks, genreImage, toPlayable } from '../api/catalog'
import { TrackRow } from '../components/TrackRow'
import { usePlayer } from '../player/PlayerContext'

export function GenrePage({ id }: { id: string }) {
  const player = usePlayer()
  const genres = useQuery({ queryKey: ['genres', 'all'], queryFn: () => fetchGenres(true) })
  const tracks = useInfiniteQuery({
    queryKey: ['genre-tracks', id],
    queryFn: ({ pageParam }) => fetchGenreTracks(id, pageParam),
    initialPageParam: 1,
    getNextPageParam: (last, all) => (all.length * last.pageSize < last.total && last.items.length > 0 ? last.page + 1 : undefined),
  })

  if (tracks.isPending) return <p aria-busy="true">Đang tải…</p>
  if (tracks.isError) {
    const notFound = tracks.error instanceof Error && tracks.error.message === '404'
    return <p className="msg msg--error" role="alert">{notFound ? 'Không tìm thấy thể loại.' : 'Không tải được thể loại. Thử lại sau.'}</p>
  }

  const genre = genres.data?.find((g) => g.id === id)
  const img = genre ? genreImage(genre) : null
  const items = tracks.data.pages.flatMap((p) => p.items)

  return (
    <section className="genre-page">
      <header className="genre-page__head">
        {img && <img src={img} alt="" />}
        <h1>{genre?.name ?? 'Thể loại'}</h1>
      </header>
      {items.length === 0 ? <p>Chưa có bài hát nào trong thể loại này.</p> : (
        <ul className="plain" aria-label="Bài hát trong thể loại">
          {items.map((t, i) => (
            <TrackRow key={t.id} index={i} track={toPlayable(t)} showCover coverUrl={t.coverUrl} albumTitle={t.albumTitle} queueable
              onPlay={() => player.playTrack(toPlayable(t))} />
          ))}
        </ul>
      )}
      {tracks.isFetchNextPageError && <p className="msg msg--error" role="alert">Không tải thêm được. Thử lại sau.</p>}
      {tracks.hasNextPage && (
        <button type="button" className="btn btn--ghost genre-page__more" disabled={tracks.isFetchingNextPage}
          onClick={() => void tracks.fetchNextPage()}>
          {tracks.isFetchingNextPage ? 'Đang tải…' : 'Tải thêm'}
        </button>
      )}
    </section>
  )
}
