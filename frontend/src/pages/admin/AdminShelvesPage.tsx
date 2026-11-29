import { useState, type FormEvent } from 'react'
import { MSG, createShelf, errorText, patchShelf, putShelfItems, type AdminShelf, type ShelfItemType } from './adminApi'
import { EntityPicker, ErrorLine, ListState, Pager, useAdminList } from './AdminCommon'

const TYPES: { value: ShelfItemType; label: string; kind: 'tracks' | 'albums' | 'artists' }[] = [
  { value: 'Track', label: 'Bài hát', kind: 'tracks' },
  { value: 'Album', label: 'Album', kind: 'albums' },
  { value: 'Artist', label: 'Nghệ sĩ', kind: 'artists' },
]
const typeLabel = (t: ShelfItemType) => TYPES.find((x) => x.value === t)?.label ?? t

const cleanTitle = (v: string) => { const t = v.trim(); return t.length >= 1 && t.length <= 100 ? t : null }
/** '' → null; otherwise an integer 0–100000, or undefined when invalid. */
function parsePosition(v: string): number | null | undefined {
  const t = v.trim()
  if (!t) return null
  if (!/^\d{1,6}$/.test(t)) return undefined
  const n = Number(t)
  return n <= 100_000 ? n : undefined
}

type Item = { itemType: ShelfItemType; itemId: string; title: string }

function CreateShelf({ onCreated }: { onCreated: () => void }) {
  const [title, setTitle] = useState('')
  const [position, setPosition] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    const t = cleanTitle(title)
    const p = parsePosition(position)
    if (!t || p === undefined) { setError(MSG.invalid); return }
    setBusy(true); setError(null)
    try {
      await createShelf({ title: t, ...(p !== null ? { position: p } : {}) })
      setTitle(''); setPosition('')
      onCreated()
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="admin-form" onSubmit={(e) => void submit(e)} aria-labelledby="shelf-create-h">
      <h2 id="shelf-create-h">Thêm shelf</h2>
      <ErrorLine error={error} />
      <label className="field">Tiêu đề shelf
        <input type="text" maxLength={100} value={title} onChange={(e) => setTitle(e.target.value)} />
      </label>
      <label className="field">Vị trí
        <input type="number" min={0} max={100000} value={position} onChange={(e) => setPosition(e.target.value)} />
      </label>
      <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Tạo shelf</button>
    </form>
  )
}

function EditShelf({ shelf, onSaved, onClose }: { shelf: AdminShelf; onSaved: () => void; onClose: () => void }) {
  const [title, setTitle] = useState(shelf.title)
  const [position, setPosition] = useState(String(shelf.position))
  const [metaError, setMetaError] = useState<string | null>(null)
  const [metaOk, setMetaOk] = useState(false)
  const [items, setItems] = useState<Item[]>(() =>
    [...shelf.items].sort((a, b) => a.position - b.position).map((i) => ({
      itemType: i.itemType, itemId: i.itemId, title: i.title ?? `(không còn tồn tại) ${i.itemId.slice(0, 8)}`,
    })))
  const [type, setType] = useState<ShelfItemType>('Track')
  const [itemsError, setItemsError] = useState<string | null>(null)
  const [itemsOk, setItemsOk] = useState(false)
  const [busy, setBusy] = useState(false)

  const saveMeta = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    setMetaOk(false)
    const t = cleanTitle(title)
    const p = parsePosition(position)
    if (!t || p === undefined || p === null) { setMetaError(MSG.invalid); return }
    setBusy(true); setMetaError(null)
    try {
      await patchShelf(shelf.id, { title: t, position: p })
      setMetaOk(true)
      onSaved()
    } catch (err) {
      setMetaError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  const add = (o: { id: string; name: string }) => {
    setItemsOk(false)
    if (items.some((i) => i.itemType === type && i.itemId === o.id)) { setItemsError(MSG.shelfItems); return }
    if (items.length >= 200) { setItemsError(MSG.invalid); return }
    setItemsError(null)
    setItems([...items, { itemType: type, itemId: o.id, title: o.name }])
  }
  const move = (index: number, delta: number) => {
    const target = index + delta
    if (target < 0 || target >= items.length) return
    const next = [...items]
    ;[next[index], next[target]] = [next[target], next[index]]
    setItems(next); setItemsOk(false)
  }
  const remove = (index: number) => { setItems(items.filter((_, i) => i !== index)); setItemsOk(false) }

  const saveItems = async () => {
    if (busy) return
    setItemsOk(false)
    setBusy(true); setItemsError(null)
    try {
      await putShelfItems(shelf.id, items.map((i) => ({ itemType: i.itemType, itemId: i.itemId })))
      setItemsOk(true)
      onSaved()
    } catch (err) {
      setItemsError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  const kind = TYPES.find((t) => t.value === type)!.kind

  return (
    <section className="admin-editor" aria-labelledby="shelf-edit-h">
      <div className="row">
        <h2 id="shelf-edit-h">Sửa: {shelf.title}</h2>
        <button type="button" className="btn btn--ghost btn--sm" onClick={onClose}>Đóng</button>
      </div>
      <form className="admin-form" onSubmit={(e) => void saveMeta(e)}>
        <ErrorLine error={metaError} />
        {metaOk && <p role="status" className="msg msg--ok">Đã lưu.</p>}
        <label className="field">Tiêu đề mới
          <input type="text" maxLength={100} value={title} onChange={(e) => setTitle(e.target.value)} />
        </label>
        <label className="field">Vị trí mới
          <input type="number" min={0} max={100000} value={position} onChange={(e) => setPosition(e.target.value)} />
        </label>
        <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Lưu shelf</button>
      </form>

      <h3>Các mục</h3>
      <ErrorLine error={itemsError} />
      {itemsOk && <p role="status" className="msg msg--ok">Đã lưu danh sách.</p>}
      {items.length === 0 ? <p>Shelf chưa có mục nào.</p> : (
        <ol className="plain admin-items">
          {items.map((i, index) => (
            <li key={`${i.itemType}:${i.itemId}`} className="admin-item">
              <span className="admin-item__text"><span className="admin-item__type">{typeLabel(i.itemType)}</span> {i.title}</span>
              <span className="admin-actions">
                <button type="button" className="icon-btn icon-btn--sm" aria-label={`Đưa ${i.title} lên`} disabled={index === 0} onClick={() => move(index, -1)}>↑</button>
                <button type="button" className="icon-btn icon-btn--sm" aria-label={`Đưa ${i.title} xuống`} disabled={index === items.length - 1} onClick={() => move(index, 1)}>↓</button>
                <button type="button" className="icon-btn icon-btn--sm" aria-label={`Bỏ ${i.title}`} onClick={() => remove(index)}>×</button>
              </span>
            </li>
          ))}
        </ol>
      )}
      <div className="admin-form">
        <label className="field">Loại mục
          <select value={type} onChange={(e) => setType(e.target.value as ShelfItemType)}>
            {TYPES.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
          </select>
        </label>
        <EntityPicker key={type} label="Tìm mục" noun="mục" kind={kind} onPick={add} />
        <button type="button" className="btn btn--primary btn--sm" disabled={busy} onClick={() => void saveItems()}>Lưu danh sách</button>
      </div>
    </section>
  )
}

export function AdminShelvesPage() {
  const list = useAdminList<AdminShelf>('shelves')
  const [editing, setEditing] = useState<string | null>(null)
  const data = list.query.data
  const current = data?.items.find((s) => s.id === editing)

  return (
    <section className="admin-page">
      <h1>Shelf</h1>
      <CreateShelf onCreated={() => void list.refresh()} />
      <ListState query={list.query} />
      {data && (data.items.length === 0 ? <p>Chưa có shelf nào.</p> : (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead>
              <tr><th scope="col">Vị trí</th><th scope="col">Tiêu đề</th><th scope="col">Mục</th><th scope="col">Thao tác</th></tr>
            </thead>
            <tbody>
              {data.items.map((s) => (
                <tr key={s.id}>
                  <td>{s.position}</td><td>{s.title}</td>
                  <td>{s.items.length === 0 ? '—' : s.items.map((i) => i.title ?? '—').join(', ')}</td>
                  <td><button type="button" className="btn btn--ghost btn--sm" aria-label={`Sửa shelf ${s.title}`} onClick={() => setEditing(s.id)}>Sửa</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      <Pager data={data} page={list.page} setPage={list.setPage} />
      {current && <EditShelf key={current.id} shelf={current} onSaved={() => void list.refresh()} onClose={() => setEditing(null)} />}
    </section>
  )
}
