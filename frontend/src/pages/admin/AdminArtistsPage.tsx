import { useState, type FormEvent } from 'react'
import { MSG, checkImage, createArtist, errorText, patchArtist, uploadImage, type AdminArtist } from './adminApi'
import { adminImageUrl, ErrorLine, ImageFileField, ImageUpload, ListState, Pager, SearchBox, useAdminList, yesNo } from './AdminCommon'
import { Cover } from '../../components/Cover'

const cleanName = (v: string) => { const t = v.trim(); return t.length >= 1 && t.length <= 200 ? t : null }

function CreateArtist({ onCreated }: { onCreated: () => void }) {
  const [name, setName] = useState('')
  const [bio, setBio] = useState('')
  const [image, setImage] = useState<File | null>(null)
  const [fileKey, setFileKey] = useState(0)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    const n = cleanName(name)
    if (!n || bio.trim().length > 5000) { setError(MSG.invalid); return }
    const imageProblem = image ? checkImage(image) : null
    if (imageProblem) { setError(imageProblem); return }
    setBusy(true); setError(null)
    try {
      const created = await createArtist({ name: n, bio: bio.trim() || null })
      setName(''); setBio('')
      if (image) {
        try {
          await uploadImage('artist', created.id, image)
        } catch (err) {
          setError(`Đã tạo nghệ sĩ, nhưng tải ảnh không thành công. ${errorText(err)}`)
        }
        setImage(null); setFileKey((k) => k + 1)
      }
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
      <ImageFileField label="Ảnh nghệ sĩ (tùy chọn)" onPick={setImage} resetKey={fileKey} />
      <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Tạo nghệ sĩ</button>
    </form>
  )
}

function EditArtist({ artist, imageOnly, version, onSaved, onClose }: {
  artist: AdminArtist; imageOnly: boolean; version: number; onSaved: () => void; onClose: () => void
}) {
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

  if (imageOnly) {
    return (
      <section className="admin-editor" aria-labelledby="artist-image-h">
        <div className="row">
          <h2 id="artist-image-h">Ảnh nghệ sĩ: {artist.name}</h2>
          <button type="button" className="btn btn--ghost btn--sm" onClick={onClose}>Đóng</button>
        </div>
        <div className="admin-image-preview">
          <Cover title={artist.name} round size="lg" src={artist.hasImage ? adminImageUrl('artist', artist.id, version) : null} />
        </div>
        <ImageUpload target="artist" targetId={artist.id} label="Chọn ảnh nghệ sĩ mới" onDone={onSaved} />
      </section>
    )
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
  const [editing, setEditing] = useState<{ id: string; imageOnly: boolean } | null>(null)
  const data = list.query.data
  const current = data?.items.find((a) => a.id === editing?.id)
  const version = list.query.dataUpdatedAt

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
              <tr><th scope="col">Ảnh</th><th scope="col">Tên</th><th scope="col">Đã xác minh</th><th scope="col">Ẩn</th><th scope="col">Có ảnh</th><th scope="col">Bài hát</th><th scope="col">Album</th><th scope="col">Thao tác</th></tr>
            </thead>
            <tbody>
              {data.items.map((a) => (
                <tr key={a.id}>
                  <td><Cover title={a.name} round size="sm" src={a.hasImage ? adminImageUrl('artist', a.id, version) : null} /></td>
                  <td>{a.name}</td><td>{yesNo(a.isVerified)}</td><td>{yesNo(a.isHidden)}</td><td>{yesNo(a.hasImage)}</td>
                  <td>{a.trackCount}</td><td>{a.albumCount}</td>
                  <td>
                    <span className="admin-actions">
                      <button type="button" className="btn btn--ghost btn--sm" aria-label={`Ảnh nghệ sĩ ${a.name}`}
                        onClick={() => setEditing({ id: a.id, imageOnly: true })}>Ảnh</button>
                      <button type="button" className="btn btn--ghost btn--sm" aria-label={`Sửa nghệ sĩ ${a.name}`}
                        onClick={() => setEditing({ id: a.id, imageOnly: false })}>Sửa</button>
                    </span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      <Pager data={data} page={list.page} setPage={list.setPage} />
      {current && editing && <EditArtist key={`${current.id}-${editing.imageOnly}`} artist={current} imageOnly={editing.imageOnly}
        version={version} onSaved={() => void list.refresh()} onClose={() => setEditing(null)} />}
    </section>
  )
}
