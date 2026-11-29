import { useRef, useState, type FormEvent } from 'react'
import { Chips, EntityPicker, GenreChips, type Option } from './AdminCommon'
import {
  AUDIO_EXTENSIONS, COVER_EXTENSIONS, ERR_BAD, MAX_AUDIO_BYTES, MAX_COVER_BYTES, hasExtension, uploadTrack,
} from './upload'

export function AdminUploadPage() {
  const [title, setTitle] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [cover, setCover] = useState<File | null>(null)
  const [album, setAlbum] = useState<Option[]>([])
  const [artists, setArtists] = useState<Option[]>([])
  const [genreIds, setGenreIds] = useState<string[]>([])
  const [trackNumber, setTrackNumber] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState<{ id: string; title: string } | null>(null)
  const [busy, setBusy] = useState(false)
  const inFlight = useRef(false)
  const [formKey, setFormKey] = useState(0) // remounts the file inputs on reset

  const validate = (): string | null => {
    const t = title.trim()
    if (t.length < 1 || t.length > 200) return 'Tên bài hát là bắt buộc (tối đa 200 ký tự).'
    if (!file) return 'Hãy chọn tệp âm thanh.'
    if (!hasExtension(file.name, AUDIO_EXTENSIONS)) return 'Tệp âm thanh phải là MP3 hoặc M4A.'
    if (file.size > MAX_AUDIO_BYTES) return 'Tệp âm thanh vượt quá 50 MB.'
    if (cover) {
      if (!hasExtension(cover.name, COVER_EXTENSIONS)) return 'Ảnh bìa phải là JPEG hoặc PNG.'
      if (cover.size > MAX_COVER_BYTES) return 'Ảnh bìa vượt quá 5 MB.'
    }
    if (album.length === 0 || artists.length === 0 || genreIds.length === 0) return ERR_BAD
    return null
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (inFlight.current) return
    setDone(null)
    const problem = validate()
    if (problem) { setError(problem); return }
    inFlight.current = true
    setBusy(true)
    setError(null)
    const result = await uploadTrack({
      file: file!, cover, title: title.trim(), albumId: album[0].id,
      artistIds: artists.map((a) => a.id), genreIds, trackNumber,
    })
    inFlight.current = false
    setBusy(false)
    if (!result.ok) { setError(result.message); return }
    setDone({ id: result.id, title: result.title })
    setTitle(''); setFile(null); setCover(null); setAlbum([]); setArtists([]); setGenreIds([]); setTrackNumber('')
    setFormKey((k) => k + 1)
  }

  return (
    <section className="auth-card">
      <h1>Tải bài hát lên</h1>
      <form key={formKey} onSubmit={(e) => void submit(e)}>
        {error && <p role="alert" className="msg msg--error">{error}</p>}
        {done && <p role="status" className="msg msg--ok">Đã tải lên: {done.title} (mã {done.id})</p>}
        {busy && <p role="status">Đang tải lên…</p>}
        <label className="field">Tên bài hát
          <input type="text" maxLength={200} value={title} onChange={(e) => setTitle(e.target.value)} />
        </label>
        <label className="field">Tệp âm thanh
          <input type="file" accept=".mp3,.m4a" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
        <label className="field">Ảnh bìa
          <input type="file" accept=".jpg,.jpeg,.png" onChange={(e) => setCover(e.target.files?.[0] ?? null)} />
        </label>
        <div className="field">
          <EntityPicker label="Tìm album" noun="album" kind="albums" onPick={(o) => setAlbum([o])} />
          <Chips noun="album" items={album} onRemove={() => setAlbum([])} />
        </div>
        <div className="field">
          <EntityPicker label="Tìm nghệ sĩ" noun="nghệ sĩ" kind="artists"
            onPick={(o) => setArtists(artists.some((a) => a.id === o.id) ? artists : [...artists, o])} />
          <Chips noun="nghệ sĩ" items={artists} onRemove={(id) => setArtists(artists.filter((a) => a.id !== id))} />
        </div>
        <GenreChips selected={genreIds}
          onToggle={(id) => setGenreIds(genreIds.includes(id) ? genreIds.filter((g) => g !== id) : [...genreIds, id])} />
        <label className="field">Số thứ tự
          <input type="number" min={1} max={9999} value={trackNumber} onChange={(e) => setTrackNumber(e.target.value)} />
        </label>
        <button className="btn btn--primary" type="submit" disabled={busy}>Tải lên</button>
      </form>
    </section>
  )
}
