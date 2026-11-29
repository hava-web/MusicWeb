import { useState, type FormEvent } from 'react'
import { MSG, createGenre, deleteGenre, errorText, renameGenre, type AdminGenre } from './adminApi'
import { ErrorLine, ImageUpload, ListState, Pager, SearchBox, useAdminList, yesNo } from './AdminCommon'

/** Trimmed, 1–50 characters (the server also rejects control characters). */
const cleanGenre = (v: string) => { const t = v.trim(); return t.length >= 1 && t.length <= 50 ? t : null }

function CreateGenre({ onCreated }: { onCreated: () => void }) {
  const [name, setName] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    const n = cleanGenre(name)
    if (!n) { setError(MSG.invalid); return }
    setBusy(true); setError(null)
    try {
      await createGenre(n)
      setName('')
      onCreated()
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="admin-form" onSubmit={(e) => void submit(e)} aria-labelledby="genre-create-h">
      <h2 id="genre-create-h">Thêm thể loại</h2>
      <ErrorLine error={error} />
      <label className="field">Tên thể loại
        <input type="text" maxLength={50} value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Tạo thể loại</button>
    </form>
  )
}

function EditGenre({ genre, onSaved, onClose }: { genre: AdminGenre; onSaved: () => void; onClose: () => void }) {
  const [name, setName] = useState(genre.name)
  const [error, setError] = useState<string | null>(null)
  const [ok, setOk] = useState(false)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    setOk(false)
    const n = cleanGenre(name)
    if (!n) { setError(MSG.invalid); return }
    setBusy(true); setError(null)
    try {
      await renameGenre(genre.id, n)
      setOk(true)
      onSaved()
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="admin-editor" aria-labelledby="genre-edit-h">
      <div className="row">
        <h2 id="genre-edit-h">Sửa: {genre.name}</h2>
        <button type="button" className="btn btn--ghost btn--sm" onClick={onClose}>Đóng</button>
      </div>
      <form className="admin-form" onSubmit={(e) => void submit(e)}>
        <ErrorLine error={error} />
        {ok && <p role="status" className="msg msg--ok">Đã lưu.</p>}
        <label className="field">Tên mới
          <input type="text" maxLength={50} value={name} onChange={(e) => setName(e.target.value)} />
        </label>
        <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Đổi tên</button>
      </form>
      <ImageUpload target="genre" targetId={genre.id} label="Ảnh thể loại" onDone={onSaved} />
    </section>
  )
}

export function AdminGenresPage() {
  const list = useAdminList<AdminGenre>('genres')
  const [editing, setEditing] = useState<string | null>(null)
  const [confirming, setConfirming] = useState<string | null>(null)
  const [deleteError, setDeleteError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const data = list.query.data
  const current = data?.items.find((g) => g.id === editing)

  const remove = async (g: AdminGenre) => {
    if (busy) return
    setBusy(true); setDeleteError(null)
    try {
      await deleteGenre(g.id)
      setConfirming(null)
      if (editing === g.id) setEditing(null)
      void list.refresh()
    } catch (err) {
      setDeleteError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="admin-page">
      <h1>Thể loại</h1>
      <CreateGenre onCreated={() => void list.refresh()} />
      <SearchBox label="Tìm thể loại" value={list.q} onChange={list.setQ} />
      <ListState query={list.query} />
      <ErrorLine error={deleteError} />
      {data && (data.items.length === 0 ? <p>Chưa có thể loại nào.</p> : (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead>
              <tr><th scope="col">Tên</th><th scope="col">Có ảnh</th><th scope="col">Bài hát</th><th scope="col">Thao tác</th></tr>
            </thead>
            <tbody>
              {data.items.map((g) => (
                <tr key={g.id}>
                  <td>{g.name}</td><td>{yesNo(g.hasImage)}</td><td>{g.trackCount}</td>
                  <td className="admin-actions">
                    <button type="button" className="btn btn--ghost btn--sm" aria-label={`Sửa thể loại ${g.name}`} onClick={() => setEditing(g.id)}>Sửa</button>
                    {confirming === g.id ? (
                      <>
                        <button type="button" className="btn btn--ghost btn--sm" disabled={busy} aria-label={`Xác nhận xóa thể loại ${g.name}`} onClick={() => void remove(g)}>Xác nhận xóa</button>
                        <button type="button" className="btn btn--ghost btn--sm" aria-label={`Hủy xóa thể loại ${g.name}`} onClick={() => setConfirming(null)}>Hủy</button>
                      </>
                    ) : (
                      <button type="button" className="btn btn--ghost btn--sm" aria-label={`Xóa thể loại ${g.name}`} onClick={() => { setConfirming(g.id); setDeleteError(null) }}>Xóa</button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      <Pager data={data} page={list.page} setPage={list.setPage} />
      {current && <EditGenre key={current.id} genre={current} onSaved={() => void list.refresh()} onClose={() => setEditing(null)} />}
    </section>
  )
}
