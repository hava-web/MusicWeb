import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchSearch, toPlayable } from '../api/catalog'
import { Link } from '../app/router'
import { Cover } from '../components/Cover'
import { TrackRow } from '../components/TrackRow'
import { usePlayer } from '../player/PlayerContext'
import { addRecent, clearRecent, readRecent } from './recentSearches'

export function SearchPage() {
  const player = usePlayer()
  const [text, setText] = useState(() => new URLSearchParams(window.location.search).get('q') ?? '')
  const [recent, setRecent] = useState<string[]>(readRecent)
  const q = text.trim()
  const { data, isFetching, isError } = useQuery({
    queryKey: ['search', q], queryFn: () => fetchSearch(q), enabled: q.length > 0,
  })

  return (
    <section>
      <h1>Tìm kiếm</h1>
      <form role="search" onSubmit={(e) => { e.preventDefault(); setRecent(addRecent(text)) }}>
        <label className="field">
          Bài hát, album hoặc nghệ sĩ
          <input type="search" role="searchbox" value={text} onChange={(e) => setText(e.target.value)} />
        </label>
      </form>

      {q === '' && recent.length > 0 && (
        <section aria-label="Tìm kiếm gần đây">
          <div className="row">
            <h2>Tìm kiếm gần đây</h2>
            <button className="btn btn--ghost" onClick={() => { clearRecent(); setRecent([]) }}>Xóa</button>
          </div>
          <ul className="plain">
            {recent.map((r) => (
              <li key={r}><button className="btn btn--ghost" onClick={() => setText(r)}>{r}</button></li>
            ))}
          </ul>
        </section>
      )}

      {q !== '' && isFetching && <p>Đang tìm…</p>}
      {q !== '' && isError && <p className="msg msg--error" role="alert">Không tìm kiếm được. Thử lại sau.</p>}
      {q !== '' && data && (
        data.tracks.length + data.albums.length + data.artists.length === 0 ? (
          <p>Không có kết quả cho “{q}”.</p>
        ) : (
          <>
            {data.tracks.length > 0 && (
              <section><h2>Bài hát</h2>
                <ul className="plain">
                  {data.tracks.map((t, i) => <TrackRow key={t.id} index={i} track={toPlayable(t)} onPlay={() => player.playTrack(toPlayable(t))} />)}
                </ul>
              </section>
            )}
            {data.albums.length > 0 && (
              <section><h2>Album</h2>
                <div className="shelf__row">
                  {data.albums.map((a) => (
                    <Link key={a.id} className="card" href={`/albums/${a.id}`}>
                      <Cover title={a.title} /><span className="card__title">{a.title}</span><span className="card__sub">{a.artistName}</span>
                    </Link>
                  ))}
                </div>
              </section>
            )}
            {data.artists.length > 0 && (
              <section><h2>Nghệ sĩ</h2>
                <div className="shelf__row">
                  {data.artists.map((a) => (
                    <Link key={a.id} className="card" href={`/artists/${a.id}`}>
                      <Cover title={a.name} round /><span className="card__title">{a.name}</span>
                    </Link>
                  ))}
                </div>
              </section>
            )}
          </>
        )
      )}
    </section>
  )
}
