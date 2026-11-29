import { useState, type FormEvent } from 'react'
import { formatDuration } from '../../components/format'
import { MSG, errorText, patchTrack, type AdminTrack, type TrackPatch } from './adminApi'
import {
  Chips, EntityPicker, ErrorLine, GenreChips, ListState, Pager, SearchBox, useAdminList, yesNo, type Option,
} from './AdminCommon'

const sameSet = (a: string[], b: string[]) => a.length === b.length && a.every((x) => b.includes(x))

function EditTrack({ track, onSaved, onClose }: { track: AdminTrack; onSaved: () => void; onClose: () => void }) {
  const [title, setTitle] = useState(track.title)
  const [number, setNumber] = useState(track.trackNumber?.toString() ?? '')
  const [album, setAlbum] = useState<Option>({ id: track.albumId, name: track.albumTitle })
  // The list only names the primary artist; other ids get a short label until re-picked.
  const [names, setNames] = useState<Record<string, string>>({ [track.artistId]: track.artistName })
  const [artistIds, setArtistIds] = useState<string[]>(track.artistIds)
  const [genreIds, setGenreIds] = useState<string[]>(track.genreIds)
  const [hidden, setHidden] = useState(track.isHidden)
  const [error, setError] = useState<string | null>(null)
  const [ok, setOk] = useState(false)
  const [busy, setBusy] = useState(false)

  const artistOptions: Option[] = artistIds.map((id) => ({ id, name: names[id] ?? `Nghệ sĩ ${id.slice(0, 8)}` }))

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    setOk(false)
    const t = title.trim()
    const n = number.trim()
    if (t.length < 1 || t.length > 200) { setError(MSG.invalid); return }
    if (n && (!/^\d{1,4}$/.test(n) || Number(n) < 1)) { setError(MSG.invalid); return }
    if (!artistIds.includes(track.artistId)) { setError(MSG.primaryArtist); return }
    const body: TrackPatch = { title: t, ...(n ? { trackNumber: Number(n) } : {}), isHidden: hidden }
    if (album.id !== track.albumId) body.albumId = album.id
    if (!sameSet(artistIds, track.artistIds)) body.artistIds = artistIds
    if (!sameSet(genreIds, track.genreIds)) {
      if (genreIds.length === 0) { setError(MSG.invalid); return }
      body.genreIds = genreIds
    }
    setBusy(true); setError(null)
    try {
      await patchTrack(track.id, body)
      setOk(true)
      onSaved()
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="admin-editor" aria-labelledby="track-edit-h">
      <div className="row">
        <h2 id="track-edit-h">Sửa: {track.title}</h2>
        <button type="button" className="btn btn--ghost btn--sm" onClick={onClose}>Đóng</button>
      </div>
      <form className="admin-form" onSubmit={(e) => void submit(e)}>
        <ErrorLine error={error} />
        {ok && <p role="status" className="msg msg--ok">Đã lưu.</p>}
        <label className="field">Tên bài hát
          <input type="text" maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
        </label>
        <label className="field">Số thứ tự
          <input type="number" min={1} max={9999} value={number} onChange={(e) => setNumber(e.target.value)} />
        </label>
        <div className="field">
          <span>Album: {album.name}</span>
          <EntityPicker label="Đổi album" noun="album" kind="albums" onPick={setAlbum} />
        </div>
        <div className="field">
          <span>Nghệ sĩ (nghệ sĩ chính: {track.artistName})</span>
          <Chips noun="nghệ sĩ" items={artistOptions} onRemove={(id) => setArtistIds(artistIds.filter((x) => x !== id))} />
          <EntityPicker label="Thêm nghệ sĩ" noun="nghệ sĩ" kind="artists" onPick={(o) => {
            setNames({ ...names, [o.id]: o.name })
            if (!artistIds.includes(o.id)) setArtistIds([...artistIds, o.id])
          }} />
        </div>
        <GenreChips selected={genreIds} onToggle={(id) => setGenreIds(genreIds.includes(id) ? genreIds.filter((x) => x !== id) : [...genreIds, id])} />
        <label className="admin-check"><input type="checkbox" checked={hidden} onChange={(e) => setHidden(e.target.checked)} /> Ẩn bài hát</label>
        <button className="btn btn--primary btn--sm" type="submit" disabled={busy}>Lưu bài hát</button>
      </form>
    </section>
  )
}

export function AdminTracksPage() {
  const list = useAdminList<AdminTrack>('tracks')
  const [editing, setEditing] = useState<string | null>(null)
  const data = list.query.data
  const current = data?.items.find((t) => t.id === editing)

  return (
    <section className="admin-page">
      <h1>Bài hát</h1>
      <SearchBox label="Tìm bài hát" value={list.q} onChange={list.setQ} />
      <ListState query={list.query} />
      {data && (data.items.length === 0 ? <p>Chưa có bài hát nào.</p> : (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead>
              <tr>
                <th scope="col">Tên</th><th scope="col">Album</th><th scope="col">Nghệ sĩ chính</th><th scope="col">Số</th>
                <th scope="col">Thời lượng</th><th scope="col">Lượt nghe</th><th scope="col">Ẩn</th><th scope="col">Trạng thái</th><th scope="col">Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((t) => (
                <tr key={t.id}>
                  <td>{t.title}</td><td>{t.albumTitle}</td><td>{t.artistName}</td><td>{t.trackNumber ?? '—'}</td>
                  <td>{formatDuration(t.durationMs)}</td><td>{t.playsCount}</td><td>{yesNo(t.isHidden)}</td>
                  <td>{t.isDeleted ? 'Đã xóa' : 'Còn'}</td>
                  <td><button type="button" className="btn btn--ghost btn--sm" aria-label={`Sửa bài hát ${t.title}`} onClick={() => setEditing(t.id)}>Sửa</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
      <Pager data={data} page={list.page} setPage={list.setPage} />
      {current && <EditTrack key={current.id} track={current} onSaved={() => void list.refresh()} onClose={() => setEditing(null)} />}
    </section>
  )
}
