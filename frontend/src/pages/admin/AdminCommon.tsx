import { useState, type ReactNode } from 'react'
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, usePathname } from '../../app/router'
import {
  PAGE_SIZE, checkImage, errorText, fetchList, uploadImage,
  type AdminAlbum, type AdminArtist, type AdminGenre, type AdminTrack, type ImageTarget, type ListKind, type Paged,
} from './adminApi'

const NAV = [
  { href: '/admin/artists', label: 'Nghệ sĩ' },
  { href: '/admin/albums', label: 'Album' },
  { href: '/admin/genres', label: 'Thể loại' },
  { href: '/admin/tracks', label: 'Bài hát' },
  { href: '/admin/shelves', label: 'Shelf' },
  { href: '/admin/upload', label: 'Tải lên' },
]

export function AdminNav() {
  const path = usePathname()
  return (
    <nav className="admin-nav" aria-label="Quản trị">
      {NAV.map((n) => (
        <Link key={n.href} href={n.href} className="chip admin-nav__link" aria-current={path === n.href ? 'page' : undefined}>{n.label}</Link>
      ))}
    </nav>
  )
}

export function AdminLayout({ children }: { children: ReactNode }) {
  return (
    <div className="admin">
      <AdminNav />
      {children}
    </div>
  )
}

export function ErrorLine({ error }: { error: string | null }) {
  return error ? <p role="alert" className="msg msg--error">{error}</p> : null
}

/** Paged admin list with a search box; queries `GET /api/admin/{kind}?page&pageSize&q`. */
export function useAdminList<T>(kind: ListKind, pageSize = PAGE_SIZE) {
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const term = q.trim()
  const query = useQuery({
    queryKey: ['admin', kind, term, page, pageSize],
    queryFn: () => fetchList<T>(kind, page, term, pageSize),
    placeholderData: keepPreviousData,
  })
  const client = useQueryClient()
  return {
    q, setQ: (v: string) => { setQ(v); setPage(1) }, page, setPage, query,
    refresh: () => client.invalidateQueries({ queryKey: ['admin', kind] }),
  }
}

export function SearchBox({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }) {
  return (
    <label className="field admin-search">{label}
      <input type="search" maxLength={200} value={value} onChange={(e) => onChange(e.target.value)} />
    </label>
  )
}

export function Pager({ data, page, setPage }: { data: Paged<unknown> | undefined; page: number; setPage: (p: number) => void }) {
  if (!data) return null
  const pages = Math.max(1, Math.ceil(data.total / data.pageSize))
  return (
    <div className="admin-pager">
      <button type="button" className="btn btn--ghost btn--sm" disabled={page <= 1} onClick={() => setPage(page - 1)}>Trang trước</button>
      <span>Trang {page} / {pages} · {data.total} mục</span>
      <button type="button" className="btn btn--ghost btn--sm" disabled={page >= pages} onClick={() => setPage(page + 1)}>Trang sau</button>
    </div>
  )
}

export function ListState({ query }: { query: { isPending: boolean; error: unknown } }) {
  if (query.isPending) return <p role="status">Đang tải…</p>
  if (query.error) return <ErrorLine error={errorText(query.error)} />
  return null
}

export const yesNo = (v: boolean) => (v ? 'Có' : 'Không')

export type Option = { id: string; name: string }
type PickKind = 'artists' | 'albums' | 'tracks'

const optionsOf = (kind: PickKind, data: Paged<unknown> | undefined): Option[] => {
  if (!data) return []
  if (kind === 'artists') return (data.items as AdminArtist[]).map((a) => ({ id: a.id, name: a.name }))
  if (kind === 'albums') return (data.items as AdminAlbum[]).map((a) => ({ id: a.id, name: `${a.title} · ${a.artistName}` }))
  return (data.items as AdminTrack[]).map((t) => ({ id: t.id, name: `${t.title} · ${t.artistName}` }))
}

/** Search-and-pick over an admin list endpoint (hidden rows included). */
export function EntityPicker({ label, noun, kind, onPick }: {
  label: string; noun: string; kind: PickKind; onPick: (o: Option) => void
}) {
  const [q, setQ] = useState('')
  const term = q.trim()
  const { data, error } = useQuery({
    queryKey: ['admin', kind, 'pick', term],
    queryFn: () => fetchList<unknown>(kind, 1, term, 20),
    enabled: term.length > 0,
  })
  const options = term ? optionsOf(kind, data) : []
  return (
    <div className="field">
      <label className="field">{label}
        <input type="search" maxLength={200} value={q} onChange={(e) => setQ(e.target.value)} />
      </label>
      {error && term ? <ErrorLine error={errorText(error)} /> : null}
      {options.length > 0 && (
        <ul className="plain admin-options">
          {options.map((o) => (
            <li key={o.id}>
              <button type="button" className="btn btn--ghost btn--sm" aria-label={`Chọn ${noun} ${o.name}`}
                onClick={() => { onPick(o); setQ('') }}>{o.name}</button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

/** Removable chips for selected options. */
export function Chips({ noun, items, onRemove }: { noun: string; items: Option[]; onRemove: (id: string) => void }) {
  if (items.length === 0) return null
  return (
    <ul className="plain chips admin-chips">
      {items.map((o) => (
        <li key={o.id} className="chip admin-chip">
          <span>{o.name}</span>
          <button type="button" className="admin-chip__x" aria-label={`Bỏ ${noun} ${o.name}`} onClick={() => onRemove(o.id)}>×</button>
        </li>
      ))}
    </ul>
  )
}

/** JPEG/PNG upload, sent as multipart with the endpoint's field name. */
export function ImageUpload({ target, targetId, label, onDone }: {
  target: ImageTarget; targetId: string; label: string; onDone: () => void
}) {
  const [file, setFile] = useState<File | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [ok, setOk] = useState(false)
  const [busy, setBusy] = useState(false)
  const [key, setKey] = useState(0)

  const send = async () => {
    setOk(false)
    if (!file) { setError('Hãy chọn một ảnh.'); return }
    const problem = checkImage(file)
    if (problem) { setError(problem); return }
    setBusy(true); setError(null)
    try {
      await uploadImage(target, targetId, file)
      setOk(true); setFile(null); setKey((k) => k + 1)
      onDone()
    } catch (e) {
      setError(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="admin-upload">
      <label key={key} className="field">{label}
        <input type="file" accept="image/jpeg,image/png,.jpg,.jpeg,.png" onChange={(e) => { setFile(e.target.files?.[0] ?? null); setError(null); setOk(false) }} />
      </label>
      <button type="button" className="btn btn--ghost btn--sm" disabled={busy} onClick={() => void send()}>Tải ảnh lên</button>
      <ErrorLine error={error} />
      {ok && <p role="status" className="msg msg--ok">Đã tải ảnh lên.</p>}
    </div>
  )
}

/** Public image URL for an album cover or artist image. `version` changes after an upload to bust the cache. */
export function adminImageUrl(kind: 'album' | 'artist', id: string, version: number): string {
  return `/api/images/${kind}/${encodeURIComponent(id)}?v=${version}`
}

/** Optional image picker used on create forms; the parent uploads the file after the entity exists. */
export function ImageFileField({ label, onPick, resetKey }: {
  label: string; onPick: (file: File | null) => void; resetKey: number
}) {
  return (
    <label className="field" key={resetKey}>{label}
      <input type="file" accept="image/jpeg,image/png,.jpg,.jpeg,.png" onChange={(e) => onPick(e.target.files?.[0] ?? null)} />
    </label>
  )
}

/** All genres for the chip picker (the API caps a page at 200). */
export function useAllGenres() {
  return useQuery({ queryKey: ['admin', 'genres', 'all'], queryFn: () => fetchList<AdminGenre>('genres', 1, '', 200) })
}

export function GenreChips({ selected, onToggle }: { selected: string[]; onToggle: (id: string) => void }) {
  const { data, error, isPending } = useAllGenres()
  return (
    <fieldset className="admin-fieldset">
      <legend>Thể loại</legend>
      {isPending && <p role="status">Đang tải…</p>}
      {error ? <ErrorLine error={errorText(error)} /> : null}
      {data && (
        <div className="chips">
          {data.items.map((g) => (
            <button key={g.id} type="button" className="chip" aria-pressed={selected.includes(g.id)} onClick={() => onToggle(g.id)}>{g.name}</button>
          ))}
        </div>
      )}
    </fieldset>
  )
}

