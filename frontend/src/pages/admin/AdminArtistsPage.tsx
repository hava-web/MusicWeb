import { useState, type FormEvent } from 'react'
import { MSG, createArtist, errorText, patchArtist, type AdminArtist } from './adminApi'
import { ErrorLine, ImageUpload, ListState, Pager, SearchBox, useAdminList, yesNo } from './AdminCommon'

const cleanName = (v: string) => { const t = v.trim(); return t.length >= 1 && t.length <= 200 ? t : null }

function CreateArtist({ onCreated }: { onCreated: () => void }) {
  const [name, setName] = useState('')
  const [bio, setBio] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    const n = cleanName(name)
    if (!n || bio.trim().length > 5000) { setError(MSG.invalid); return }
    setBusy(true); setError(null)
    try {
      await createArtist({ name: n, bio: bio.trim() || null })
      setName(''); setBio('')
      onCreated()
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="admin-form" onSubmit={(e) => void submit(e)} aria-labelledby="artist-create-h">
      <h2 id="artist-create-h">Thêm nghệ sĩ</h2>
      <ErrorLine error={error} />
      <label className="field">Tên nghệ sĩ
        <input type="text" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <label className="field">Giới thiệu
        <textarea maxLength={5000} rows={3} value={bio} onChange={(e) => setBio(e.target.value)} />
      </label>
      <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Tạo nghệ sĩ</button>
    </form>
  )
}

function EditArtist({ artist, onSaved, onClose }: { artist: AdminArtist; onSaved: () => void; onClose: () => void }) {
  const [name, setName] = useState(artist.name)
  const [bio, setBio] = useState(artist.bio ?? '')
  const [verified, setVerified] = useState(artist.isVerified)
  const [hidden, setHidden] = useState(artist.isHidden)
  const [error, setError] = useState<string | null>(null)
  const [ok, setOk] = useState(false)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    setOk(false)
    const n = cleanName(name)
    if (!n || bio.trim().length > 5000) { setError(MSG.invalid); return }
    setBusy(true); setError(null)
    try {
      // An empty bio clears it on the server.
      await patchArtist(artist.id, { name: n, bio: bio.trim(), isVerified: verified, isHidden: hidden })
      setOk(true)
      onSaved()
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="admin-editor" aria-labelledby="artist-edit-h">
      <div className="row">
        <h2 id="artist-edit-h">Sửa: {artist.name}</h2>
        <button type="button" className="btn btn--ghost btn--sm" onClick={onClose}>Đóng</button>
      </div>
      <form className="admin-form" onSubmit={(e) => void submit(e)}>
        <ErrorLine error={error} />
        {ok && <p role="status" className="msg msg--ok">Đã lưu.</p>}
        <label className="field">Tên
          <input type="text" maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
        </label>
        <label className="field">Giới thiệu nghệ sĩ
          <textarea maxLength={5000} rows={4} value={bio} onChange={(e) => setBio(e.target.value)} />
        </label>
        <label className="admin-check"><input type="checkbox" checked={verified} onChange={(e) => setVerified(e.target.checked)} /> Đã xác minh</label>
        <label className="admin-check"><input type="checkbox" checked={hidden} onChange={(e) => setHidden(e.target.checked)} /> Ẩn nghệ sĩ</label>
        <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Lưu nghệ sĩ</button>
      </form>
      <ImageUpload target="artist" targetId={artist.id} label="Ảnh nghệ sĩ" onDone={onSaved} />
    </section>
  )
}

export function AdminArtistsPage() {
  const list = useAdminList<AdminArtist>('artists')
  const [editing, setEditing] = useState<string | null>(null)
  const data = list.query.data
  const current = data?.items.find((a) => a.id === editing)

  return (
    <section className="admin-page">
      <h1>Nghệ sĩ</h1>
      <CreateArtist onCreated={() => void list.refresh()} />
      <SearchBox label="Tìm nghệ sĩ" value={list.q} onChange={list.setQ} />
      <ListState query={list.query} />
      {data && (data.items.length === 0 ? <p>Chưa có nghệ sĩ nào.</p> : (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead>
              <tr><th scope="col">Tên</th><th scope="col">Đã xác minh</th><th scope="col">Ẩn</th><th scope="col">Có ảnh</th><th scope="col">Bài hát</th><th scope="col">Album</th><th scope="col">Thao tác</th></tr>
            </thead>
            <tbody>
              {data.items.map((a) => (
                <tr key={a.id}>
                  <td>{a.name}</td><td>{yesNo(a.isVerified)}</td><td>{yesNo(a.isHidden)}</td><td>{yesNo(a.hasImage)}</td>
                  <td>{a.trackCount}</td><td>{a.albumCount}</td>
                  <td><button type="button" className="btn btn--ghost btn--sm" aria-label={`Sửa nghệ sĩ ${a.name}`} onClick={() => setEditing(a.id)}>Sửa</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      <Pager data={data} page={list.page} setPage={list.setPage} />
      {current && <EditArtist key={current.id} artist={current} onSaved={() => void list.refresh()} onClose={() => setEditing(null)} />}
    </section>
  )
}
