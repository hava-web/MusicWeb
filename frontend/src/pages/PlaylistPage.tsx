import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  closestCenter, DndContext, KeyboardSensor, PointerSensor, useSensor, useSensors, type DragEndEvent,
} from '@dnd-kit/core'
import { arrayMove, SortableContext, sortableKeyboardCoordinates, useSortable, verticalListSortingStrategy } from '@dnd-kit/sortable'
import { CSS } from '@dnd-kit/utilities'
import {
  deletePlaylist, fetchPlaylist, GENERIC_COPY, MAX_TRACKS_PER_PLAYLIST, NAME_INVALID_COPY, removeTrack, renamePlaylist,
  REORDER_FAILED_COPY, saveOrder, validName, type Playlist, type PlaylistTrack,
} from '../api/library'
import { navigate } from '../app/router'
import { formatDuration } from '../components/format'
import { useRequireSignedIn } from '../library/useRequireSignedIn'
import { usePlayer, type PlayableTrack } from '../player/PlayerContext'
import { TrackNumber } from '../components/EqualizerBars'

const toPlayable = (t: PlaylistTrack): PlayableTrack => ({
  id: t.trackId, title: t.title ?? 'Không khả dụng', artistName: t.artistName ?? '', durationMs: t.durationMs, isAvailable: t.isAvailable,
})

type RowProps = { track: PlaylistTrack; index: number; onPlay: () => void; onRemove: () => void }

function SortableRow({ track, index, onPlay, onRemove }: RowProps) {
  const { attributes, listeners, setNodeRef, transform, transition, isDragging } = useSortable({ id: track.trackId })
  const ok = track.isAvailable
  const title = track.title ?? 'Không khả dụng'
  const { current } = usePlayer()
  return (
    <li
      ref={setNodeRef}
      style={{ transform: CSS.Transform.toString(transform), transition }}
      className={`track track--actions${ok ? '' : ' track--unavailable'}${isDragging ? ' track--dragging' : ''}${current?.id === track.trackId ? ' track--active' : ''}`}
    >
      <TrackNumber trackId={track.trackId} index={index} />
      <button className="track__play" disabled={!ok} aria-label={`Phát ${title}`} onClick={() => ok && onPlay()}>
        <span className="track__title">{title}</span>
        <span className="track__artist">{ok ? track.artistName : 'Không khả dụng'}</span>
      </button>
      <span className="duration">{ok ? formatDuration(track.durationMs) : ''}</span>
      <span className="row">
        <button className="icon-btn" aria-label={`Kéo để sắp xếp ${title}`} {...attributes} {...listeners}>⠿</button>
        <button className="btn btn--ghost" aria-label={`Xóa ${title} khỏi playlist`} onClick={onRemove}>Xóa</button>
      </span>
    </li>
  )
}

export function PlaylistPage({ id }: { id: string }) {
  const { signedIn, loading } = useRequireSignedIn()
  const player = usePlayer()
  const qc = useQueryClient()
  const key = ['playlist', id]
  const { data, isPending, isError } = useQuery({ queryKey: key, queryFn: () => fetchPlaylist(id), enabled: signedIn })
  const [error, setError] = useState<string | null>(null)
  const [editing, setEditing] = useState<string | null>(null)
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 5 } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  )

  if (loading || !signedIn) return null
  if (isPending) return <p>Đang tải…</p>
  if (isError) return <p className="msg msg--error" role="alert">Không tìm thấy playlist.</p>

  const tracks = data.tracks
  const playables = tracks.map(toPlayable)

  const onDragEnd = async ({ active, over }: DragEndEvent) => {
    if (!over || active.id === over.id) return
    const from = tracks.findIndex((t) => t.trackId === active.id)
    const to = tracks.findIndex((t) => t.trackId === over.id)
    if (from < 0 || to < 0) return
    const previous = data
    const next: Playlist = { ...data, tracks: arrayMove(tracks, from, to).map((t, i) => ({ ...t, position: i })) }
    qc.setQueryData(key, next)
    setError(null)
    const r = await saveOrder(id, next.tracks.map((t) => t.trackId))
    if (r.status !== 204) {
      qc.setQueryData(key, previous) // revert
      setError(REORDER_FAILED_COPY)
    }
  }

  const remove = async (trackId: string) => {
    const r = await removeTrack(id, trackId)
    if (r.status === 204) { setError(null); await qc.invalidateQueries({ queryKey: key }); await qc.invalidateQueries({ queryKey: ['playlists'] }) }
    else setError(GENERIC_COPY)
  }

  const rename = async (e: FormEvent) => {
    e.preventDefault()
    const name = validName(editing ?? '')
    if (!name) return setError(NAME_INVALID_COPY)
    const r = await renamePlaylist(id, name)
    if (r.status === 204) { setEditing(null); setError(null); await qc.invalidateQueries({ queryKey: key }); await qc.invalidateQueries({ queryKey: ['playlists'] }) }
    else setError(r.status === 400 ? NAME_INVALID_COPY : GENERIC_COPY)
  }

  const del = async () => {
    const r = await deletePlaylist(id)
    if (r.status === 204) { await qc.invalidateQueries({ queryKey: ['playlists'] }); navigate('/library') }
    else setError(GENERIC_COPY)
  }

  const firstPlayable = playables.findIndex((t) => t.isAvailable)
  return (
    <section>
      <header className="hero">
        <div>
          <p className="eyebrow">Playlist</p>
          {editing === null ? <h1>{data.name}</h1> : (
            <form className="row" onSubmit={(e) => void rename(e)}>
              <label className="field">Tên playlist
                <input className="input" value={editing} maxLength={200} onChange={(e) => setEditing(e.target.value)} />
              </label>
              <button className="btn btn--primary">Lưu</button>
              <button type="button" className="btn btn--ghost" onClick={() => setEditing(null)}>Hủy</button>
            </form>
          )}
          <p className="card__sub">{tracks.length}/{MAX_TRACKS_PER_PLAYLIST} bài hát</p>
          <div className="row">
            <button className="btn btn--primary" disabled={firstPlayable < 0} onClick={() => player.playAlbum(playables, firstPlayable)}>Phát</button>
            <button className="btn btn--ghost" onClick={() => setEditing(data.name)}>Đổi tên</button>
            <button className="btn btn--ghost" onClick={() => void del()}>Xóa playlist</button>
          </div>
        </div>
      </header>
      {error && <p className="msg msg--error" role="alert">{error}</p>}
      {tracks.length === 0 && <p>Playlist này chưa có bài hát nào.</p>}
      <DndContext sensors={sensors} collisionDetection={closestCenter} onDragEnd={(e) => void onDragEnd(e)}>
        <SortableContext items={tracks.map((t) => t.trackId)} strategy={verticalListSortingStrategy}>
          <ol className="plain">
            {tracks.map((t, i) => (
              <SortableRow key={t.trackId} track={t} index={i} onPlay={() => player.playAlbum(playables, i)} onRemove={() => void remove(t.trackId)} />
            ))}
          </ol>
        </SortableContext>
      </DndContext>
    </section>
  )
}
