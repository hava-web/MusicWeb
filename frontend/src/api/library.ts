import { apiFetch } from '../auth/api'

export type PlaylistSummary = { id: string; name: string; trackCount: number; createdAt: string }
export type PlaylistTrack = {
  trackId: string; position: number; isAvailable: boolean; title: string | null; artistId: string | null
  artistName: string | null; albumId: string | null; albumTitle: string | null; coverKey: string | null; durationMs: number | null
}
export type Playlist = { id: string; name: string; createdAt: string; tracks: PlaylistTrack[] }
export type LikedTrack = {
  id: string; isAvailable: boolean; title: string | null; albumId: string | null; artistName: string | null; durationMs: number | null
}
export type SavedAlbum = { id: string; title: string; coverKey: string | null; artistName: string; coverUrl?: string | null }
export type FollowedArtist = { id: string; name: string; imageKey: string | null; imageUrl?: string | null }

export const MAX_TRACKS_PER_PLAYLIST = 500
export const MAX_PLAYLISTS = 200
export const NAME_MAX = 100

export const LIMIT_COPY = 'Đã đạt giới hạn. Vui lòng xóa bớt để thêm mới.'
export const REORDER_FAILED_COPY = 'Không thể lưu thứ tự. Thử lại sau.'
export const NAME_INVALID_COPY = 'Tên playlist phải dài 1 đến 100 ký tự.'
export { ERROR_GENERIC as GENERIC_COPY } from '../auth/api'

/** Trimmed name, or null when it is not 1-100 characters. The server stays authoritative. */
export function validName(raw: string): string | null {
  const name = raw.trim()
  return name.length >= 1 && name.length <= NAME_MAX ? name : null
}

async function get<T>(path: string): Promise<T> {
  const res = await apiFetch(path)
  if (!res.ok) throw new Error(String(res.status))
  return (await res.json()) as T
}

/** Write through the shared wrapper; resolves to the HTTP status (0 when the request itself failed). */
async function write(path: string, method: string, body?: unknown): Promise<{ status: number; limit: boolean }> {
  try {
    const res = await apiFetch(path, { method, body: body === undefined ? undefined : JSON.stringify(body) })
    let limit = false
    if (res.status === 409) {
      const msg = ((await res.json().catch(() => null)) as { message?: string } | null)?.message ?? ''
      limit = msg.startsWith('Đã đạt giới hạn')
    }
    return { status: res.status, limit }
  } catch {
    return { status: 0, limit: false }
  }
}

const enc = encodeURIComponent
export const fetchPlaylists = () => get<PlaylistSummary[]>('/api/me/playlists')
export const fetchPlaylist = (id: string) => get<Playlist>(`/api/me/playlists/${enc(id)}`)
export const fetchLiked = () => get<LikedTrack[]>('/api/me/liked')
export const fetchSavedAlbums = () => get<SavedAlbum[]>('/api/me/saved-albums')
export const fetchFollows = () => get<FollowedArtist[]>('/api/me/follows')

export const createPlaylist = (name: string) => write('/api/me/playlists', 'POST', { name })
export const renamePlaylist = (id: string, name: string) => write(`/api/me/playlists/${enc(id)}`, 'PATCH', { name })
export const deletePlaylist = (id: string) => write(`/api/me/playlists/${enc(id)}`, 'DELETE')
export const addTrack = (id: string, trackId: string) => write(`/api/me/playlists/${enc(id)}/tracks`, 'POST', { trackId })
export const removeTrack = (id: string, trackId: string) => write(`/api/me/playlists/${enc(id)}/tracks/${enc(trackId)}`, 'DELETE')
export const saveOrder = (id: string, trackIds: string[]) => write(`/api/me/playlists/${enc(id)}/order`, 'PUT', { trackIds })
export const unlikeTrack = (trackId: string) => write(`/api/me/liked/${enc(trackId)}`, 'DELETE')
export const likeTrack = (trackId: string) => write(`/api/me/liked/${enc(trackId)}`, 'PUT')
export const fetchIsLiked = async (trackId: string) => (await get<{ active: boolean }>(`/api/me/liked/${enc(trackId)}`)).active
