import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchGenres, fetchSearch, genreImage, toPlayable } from '../api/catalog'
import { Link, replaceUrl } from '../app/router'
import { Cover } from '../components/Cover'
import { TrackRow } from '../components/TrackRow'
import { usePlayer } from '../player/PlayerContext'
import { addRecent, clearRecent, readRecent } from './recentSearches'

export const SEARCH_DEBOUNCE_MS = 300

export function SearchPage() {
  const player = usePlayer()
  const [text, setText] = useState(() => new URLSearchParams(window.location.search).get('q') ?? '')
  const [debounced, setDebounced] = useState(text.trim())
  const [recent, setRecent] = useState<string[]>(readRecent)
  const typed = text.trim()
  const q = debounced

  useEffect(() => {
    const id = window.setTimeout(() => setDebounced(typed), SEARCH_DEBOUNCE_MS)
    return () => window.clearTimeout(id)
  }, [typed])

  const onChange = (value: string) => {
    setText(value)
    const t = value.trim()
    replaceUrl(t ? `/search?q=${encodeURIComponent(t)}` : '/search')
  }

  const search = useQuery({ queryKey: ['search', q], queryFn: () => fetchSearch(q), enabled: q.length > 0 })
  const genres = useQuery({ queryKey: ['genres'], queryFn: () => fetchGenres(), enabled: typed === '' })
  const data = search.data
  const total = data ? data.tracks.length + data.albums.length + data.artists.length : 0

  const saved = useRef<string | null>(null)
  useEffect(() => {
    if (data && total > 0 && saved.current !== q) {
      saved.current = q
      setRecent(addRecent(q))
    }
  }, [data, total, q])

  const showResults = typed !== '' && q === typed
  const genreList = genres.data ?? []

  return (
    <section className="search">
      <h1>Tìm kiếm</h1>
      <form role="search" className="search__field" onSubmit={(e) => e.preventDefault()}>
        <label className="field">
          Bài hát, album hoặc nghệ sĩ
          <input type="search" role="searchbox" value={text} onChange={(e) => onChange(e.target.value)} />
        </label>
      </form>

      {typed === '' && recent.length > 0 && (
        <section aria-labelledby="search-recent">
          <div className="section-head">
            <h2 id="search-recent">Tìm kiếm gần đây</h2>
            <button type="button" className="link-btn" onClick={() => { clearRecent(); setRecent([]) }}>Xóa</button>
          </div>
          <ul className="plain recent">
            {recent.map((r) => (
              <li key={r}><button type="button" className="chip" onClick={() => onChange(r)}>{r}</button></li>
            ))}
          </ul>
        </section>
      )}

      {typed === '' && genreList.length > 0 && (
        <section aria-labelledby="search-browse">
          <div className="section-head"><h2 id="search-browse">Duyệt tất cả</h2></div>
          <div className="grid">
            {genreList.map((g, idx) => {
              const img = genreImage(g)
              return (
                <Link key={g.id} className={`genre genre--${idx % 4}`} href={`/genres/${g.id}`}>
                  {img && <img className="genre__img" src={img} alt="" loading="lazy" />}
                  <span className="genre__name">{g.name}</span>
                </Link>
              )
            })}
          </div>
        </section>
      )}

      {typed !== '' && (search.isFetching || !showResults) && !search.isError && <p aria-live="polite">Đang tìm…</p>}
      {typed !== '' && showResults && search.isError && (
        <p className="msg msg--error" role="alert">Không tìm kiếm được. Thử lại sau.</p>
      )}
      {showResults && data && (total === 0 ? (
        <p>Không có kết quả cho “{q}”.</p>
      ) : (
        <>
          {data.tracks.length > 0 && (
            <section aria-labelledby="search-tracks"><h2 id="search-tracks">Bài hát</h2>
              <ul className="plain">
                {data.tracks.map((t, i) => (
                  <TrackRow key={t.id} index={i} track={toPlayable(t)} showCover coverUrl={t.coverUrl} albumTitle={t.albumTitle} queueable
                    onPlay={() => player.playTrack(toPlayable(t))} />
                ))}
              </ul>
            </section>
          )}
          {data.albums.length > 0 && (
            <section aria-labelledby="search-albums"><h2 id="search-albums">Album</h2>
              <div className="grid">
                {data.albums.map((a) => (
                  <Link key={a.id} className="card" href={`/albums/${a.id}`}>
                    <Cover title={a.title} src={a.coverUrl} />
                    <span className="card__title">{a.title}</span><span className="card__sub">{a.artistName}</span>
                  </Link>
                ))}
              </div>
            </section>
          )}
          {data.artists.length > 0 && (
            <section aria-labelledby="search-artists"><h2 id="search-artists">Nghệ sĩ</h2>
              <div className="grid">
                {data.artists.map((a) => (
                  <Link key={a.id} className="card" href={`/artists/${a.id}`}>
                    <Cover title={a.name} round src={a.imageUrl} /><span className="card__title">{a.name}</span>
                  </Link>
                ))}
              </div>
            </section>
          )}
        </>
      ))}
    </section>
  )
}
