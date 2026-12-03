import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  createPlaylist, fetchFollows, fetchPlaylists, fetchSavedAlbums, GENERIC_COPY, LIMIT_COPY, MAX_PLAYLISTS,
  NAME_INVALID_COPY, validName,
} from '../api/library'
import { Link, navigate, useSearch } from '../app/router'
import { Cover } from '../components/Cover'
import { useRequireSignedIn } from '../library/useRequireSignedIn'

type Tab = 'playlists' | 'albums' | 'artists'
const TABS: { id: Tab; label: string }[] = [
  { id: 'playlists', label: 'Playlist' },
  { id: 'albums', label: 'Album đã lưu' },
  { id: 'artists', label: 'Nghệ sĩ đang theo dõi' },
]

function Status({ q }: { q: { isPending: boolean; isError: boolean } }) {
  if (q.isPending) return <p>Đang tải…</p>
  if (q.isError) return <p className="msg msg--error" role="alert">{GENERIC_COPY}</p>
  return null
}

function PlaylistsTab({ enabled }: { enabled: boolean }) {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['playlists'], queryFn: fetchPlaylists, enabled })
  const [name, setName] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const inputRef = useRef<HTMLInputElement>(null)
  // The "+" button in the sidebar opens this page with ?new=1: put the cursor in the name field.
  const search = useSearch()
  useEffect(() => {
    if (new URLSearchParams(search).get('new') === '1') inputRef.current?.focus()
  }, [search])

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    const valid = validName(name)
    if (!valid) return setError(NAME_INVALID_COPY)
    setBusy(true)
    const r = await createPlaylist(valid)
    setBusy(false)
    if (r.status === 201) {
      setName(''); setError(null)
      await qc.invalidateQueries({ queryKey: ['playlists'] })
    } else setError(r.status === 409 ? LIMIT_COPY : r.status === 400 ? NAME_INVALID_COPY : GENERIC_COPY)
  }

  return (
    <div>
      <form className="lib-create" onSubmit={(e) => void submit(e)}>
        <label className="field">
          Tên playlist
          <span className="lib-create__row">
            <input ref={inputRef} className="input" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} />
            <button className="btn btn--primary" disabled={busy}>Tạo playlist</button>
          </span>
        </label>
        {q.data && <p className="card__sub lib-create__count">{q.data.length}/{MAX_PLAYLISTS} playlist</p>}
      </form>
      {error && <p className="msg msg--error" role="alert">{error}</p>}
      <Status q={q} />
      {q.data && (
        <>
          {q.data.length === 0 && <p className="lib-empty">Bạn chưa có playlist nào.</p>}
          <ul className="plain lib-list">
            {q.data.map((p) => (
              <li key={p.id}>
                <Link className="lib-item" href={`/playlists/${p.id}`}>
                  <Cover title={p.name} />
                  <span className="lib-item__text">
                    <strong className="lib-item__title">{p.name}</strong>
                    <span className="card__sub">{p.trackCount} bài hát</span>
                  </span>
                </Link>
              </li>
            ))}
          </ul>
        </>
      )}
    </div>
  )
}

function AlbumsTab({ enabled }: { enabled: boolean }) {
  const q = useQuery({ queryKey: ['saved-albums'], queryFn: fetchSavedAlbums, enabled })
  return (
    <div>
      <Status q={q} />
      {q.data?.length === 0 && <p>Bạn chưa lưu album nào.</p>}
      <div className="shelf__row">
        {q.data?.map((a) => (
          <Link key={a.id} className="card" href={`/albums/${a.id}`}>
            <Cover title={a.title} />
            <strong>{a.title}</strong>
            <span className="card__sub">{a.artistName}</span>
          </Link>
        ))}
      </div>
    </div>
  )
}

function ArtistsTab({ enabled }: { enabled: boolean }) {
  const q = useQuery({ queryKey: ['follows'], queryFn: fetchFollows, enabled })
  return (
    <div>
      <Status q={q} />
      {q.data?.length === 0 && <p>Bạn chưa theo dõi nghệ sĩ nào.</p>}
      <div className="shelf__row">
        {q.data?.map((a) => (
          <Link key={a.id} className="card" href={`/artists/${a.id}`}>
            <Cover title={a.name} round />
            <strong>{a.name}</strong>
          </Link>
        ))}
      </div>
    </div>
  )
}

export function LibraryPage() {
  const { signedIn, loading } = useRequireSignedIn()
  const [tab, setTab] = useState<Tab>('playlists')
  if (loading || !signedIn) return null
  return (
    <section className="lib">
      <h1>Thư viện</h1>
      <div className="tabs lib__tabs" role="tablist" aria-label="Thư viện">
        {TABS.map((t) => (
          <button key={t.id} role="tab" aria-selected={tab === t.id} className={`btn ${tab === t.id ? 'btn--primary' : 'btn--ghost'}`}
            onClick={() => setTab(t.id)}>{t.label}</button>
        ))}
        <button className="btn btn--ghost" onClick={() => navigate('/liked')}>Bài hát đã thích</button>
      </div>
      <div role="tabpanel">
        {tab === 'playlists' && <PlaylistsTab enabled />}
        {tab === 'albums' && <AlbumsTab enabled />}
        {tab === 'artists' && <ArtistsTab enabled />}
      </div>
    </section>
  )
}
