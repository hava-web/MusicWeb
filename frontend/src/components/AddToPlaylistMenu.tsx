import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { addTrack, fetchPlaylists, GENERIC_COPY, LIMIT_COPY } from '../api/library'
import { navigate } from '../app/router'
import { useAuth } from '../auth/AuthProvider'

export function AddToPlaylistMenu({ trackId }: { trackId: string }) {
  const { status } = useAuth()
  const [open, setOpen] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const playlists = useQuery({ queryKey: ['playlists'], queryFn: fetchPlaylists, enabled: open && status === 'signedIn' })

  const toggle = () => {
    if (status === 'guest') return navigate('/login') // guests never send a request
    setMessage(null)
    setOpen((v) => !v)
  }
  const add = async (playlistId: string) => {
    const r = await addTrack(playlistId, trackId)
    if (r.status === 204) { setOpen(false); return }
    if (r.status === 409 && !r.limit) { setOpen(false); return } // already in playlist: no-op
    setMessage(r.status === 409 ? LIMIT_COPY : GENERIC_COPY)
  }

  return (
    <span className="menu">
      <button className="btn btn--ghost" aria-expanded={open} onClick={toggle}>Thêm vào playlist</button>
      {open && (
        <div className="menu__list" role="menu" aria-label="Chọn playlist">
          {playlists.isPending && <p>Đang tải…</p>}
          {playlists.isError && <p className="msg msg--error" role="alert">{GENERIC_COPY}</p>}
          {playlists.data?.length === 0 && <p>Bạn chưa có playlist nào.</p>}
          {playlists.data?.map((p) => (
            <button key={p.id} role="menuitem" className="menu__item" onClick={() => void add(p.id)}>{p.name}</button>
          ))}
          {message && <p className="msg msg--error" role="alert">{message}</p>}
        </div>
      )}
    </span>
  )
}
