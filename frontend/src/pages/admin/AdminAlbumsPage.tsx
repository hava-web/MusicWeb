import { useState, type FormEvent } from 'react'
import { MSG, createAlbum, errorText, patchAlbum, type AdminAlbum } from './adminApi'
import {
  Chips, EntityPicker, ErrorLine, ImageUpload, ListState, Pager, SearchBox, useAdminList, yesNo, type Option,
} from './AdminCommon'

const cleanTitle = (v: string) => { const t = v.trim(); return t.length >= 1 && t.length <= 200 ? t : null }

/** '' → null; otherwise an integer year 1000–9999, or undefined when invalid. */
function parseYear(v: string): number | null | undefined {
  const t = v.trim()
  if (!t) return null
  if (!/^\d{4}$/.test(t)) return undefined
  const n = Number(t)
  return n >= 1000 && n <= 9999 ? n : undefined
}

function ArtistField({ label, artist, setArtist }: { label: string; artist: Option | null; setArtist: (o: Option | null) => void }) {
  return (
    <div className="field">
      <EntityPicker label={label} noun="nghệ sĩ" kind="artists" onPick={setArtist} />
      <Chips noun="nghệ sĩ" items={artist ? [artist] : []} onRemove={() => setArtist(null)} />
    </div>
  )
}

function CreateAlbum({ onCreated }: { onCreated: () => void }) {
  const [title, setTitle] = useState('')
  const [artist, setArtist] = useState<Option | null>(null)
  const [year, setYear] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    const t = cleanTitle(title)
    const y = parseYear(year)
    if (!t || !artist || y === undefined) { setError(MSG.invalid); return }
    setBusy(true); setError(null)
    try {
      await createAlbum({ title: t, artistId: artist.id, releaseYear: y })
      setTitle(''); setArtist(null); setYear('')
      onCreated()
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="admin-form" onSubmit={(e) => void submit(e)} aria-labelledby="album-create-h">
      <h2 id="album-create-h">Thêm album</h2>
      <ErrorLine error={error} />
      <label className="field">Tên album
        <input type="text" maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
      </label>
      <ArtistField label="Tìm nghệ sĩ" artist={artist} setArtist={setArtist} />
      <label className="field">Năm phát hành
        <input type="number" min={1000} max={9999} value={year} onChange={(e) => setYear(e.target.value)} />
      </label>
      <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Tạo album</button>
    </form>
  )
}

function EditAlbum({ album, onSaved, onClose }: { album: AdminAlbum; onSaved: () => void; onClose: () => void }) {
  const [title, setTitle] = useState(album.title)
  const [artist, setArtist] = useState<Option | null>({ id: album.artistId, name: album.artistName })
  const [year, setYear] = useState(album.releaseYear?.toString() ?? '')
  const [hidden, setHidden] = useState(album.isHidden)
  const [error, setError] = useState<string | null>(null)
  const [ok, setOk] = useState(false)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    setOk(false)
    const t = cleanTitle(title)
    const y = parseYear(year)
    if (!t || !artist || y === undefined) { setError(MSG.invalid); return }
    setBusy(true); setError(null)
    try {
      // The API cannot clear a release year: an empty field leaves it unchanged.
      await patchAlbum(album.id, { title: t, artistId: artist.id, isHidden: hidden, ...(y !== null ? { releaseYear: y } : {}) })
      setOk(true)
      onSaved()
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="admin-editor" aria-labelledby="album-edit-h">
      <div className="row">
        <h2 id="album-edit-h">Sửa: {album.title}</h2>
        <button type="button" className="btn btn--ghost btn--sm" onClick={onClose}>Đóng</button>
      </div>
      <form className="admin-form" onSubmit={(e) => void submit(e)}>
        <ErrorLine error={error} />
        {ok && <p role="status" className="msg msg--ok">Đã lưu.</p>}
        <label className="field">Tên
          <input type="text" maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
        </label>
        <ArtistField label="Đổi nghệ sĩ" artist={artist} setArtist={setArtist} />
        <label className="field">Năm
          <input type="number" min={1000} max={9999} value={year} onChange={(e) => setYear(e.target.value)} />
        </label>
        <label className="admin-check"><input type="checkbox" checked={hidden} onChange={(e) => setHidden(e.target.checked)} /> Ẩn album</label>
        <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Lưu album</button>
      </form>
      <ImageUpload target="album" targetId={album.id} label="Ảnh bìa" onDone={onSaved} />
    </section>
  )
}

export function AdminAlbumsPage() {
  const list = useAdminList<AdminAlbum>('albums')
  const [editing, setEditing] = useState<string | null>(null)
  const data = list.query.data
  const current = data?.items.find((a) => a.id === editing)

  return (
    <section className="admin-page">
      <h1>Album</h1>
      <CreateAlbum onCreated={() => void list.refresh()} />
      <SearchBox label="Tìm album" value={list.q} onChange={list.setQ} />
      <ListState query={list.query} />
      {data && (data.items.length === 0 ? <p>Chưa có album nào.</p> : (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead>
              <tr><th scope="col">Tên</th><th scope="col">Nghệ sĩ</th><th scope="col">Năm</th><th scope="col">Ẩn</th><th scope="col">Có bìa</th><th scope="col">Bài hát</th><th scope="col">Thao tác</th></tr>
            </thead>
            <tbody>
              {data.items.map((a) => (
                <tr key={a.id}>
                  <td>{a.title}</td><td>{a.artistName}</td><td>{a.releaseYear ?? '—'}</td><td>{yesNo(a.isHidden)}</td>
                  <td>{yesNo(a.hasCover)}</td><td>{a.trackCount}</td>
                  <td><button type="button" className="btn btn--ghost btn--sm" aria-label={`Sửa album ${a.title}`} onClick={() => setEditing(a.id)}>Sửa</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      <Pager data={data} page={list.page} setPage={list.setPage} />
      {current && <EditAlbum key={current.id} album={current} onSaved={() => void list.refresh()} onClose={() => setEditing(null)} />}
    </section>
  )
}
