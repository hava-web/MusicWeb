import { apiFetch } from '../../auth/api'

// Shapes of the admin API (backend/MusicWeb.Api/Admin/AdminDtos.cs, PagedResponse in AdminHttp.cs).

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number }

export type AdminArtist = {
  id: string; name: string; bio: string | null; isVerified: boolean; isHidden: boolean
  hasImage: boolean; trackCount: number; albumCount: number
}
export type AdminAlbum = {
  id: string; title: string; artistId: string; artistName: string; releaseYear: number | null
  isHidden: boolean; hasCover: boolean; trackCount: number
}
export type AdminGenre = { id: string; name: string; hasImage: boolean; trackCount: number }
export type AdminTrack = {
  id: string; title: string; trackNumber: number | null; albumId: string; albumTitle: string
  artistId: string; artistName: string; artistIds: string[]; genreIds: string[]
  durationMs: number; playsCount: number; isHidden: boolean; isDeleted: boolean
}
export type ShelfItemType = 'Track' | 'Album' | 'Artist'
export type AdminShelfItem = { itemType: ShelfItemType; itemId: string; position: number; title: string | null }
export type AdminShelf = { id: string; title: string; position: number; items: AdminShelfItem[] }

export type ListKind = 'artists' | 'albums' | 'genres' | 'tracks' | 'shelves'

export const PAGE_SIZE = 50
export const MAX_IMAGE_BYTES = 5 * 1024 * 1024

// Fixed copy. Server response bodies are never shown.
export const MSG = {
  forbidden: 'Bạn không có quyền thực hiện thao tác này.',
  invalid: 'Thông tin chưa hợp lệ. Vui lòng kiểm tra lại.',
  conflict: 'Dữ liệu bị trùng hoặc đang được dùng.',
  notFound: 'Không tìm thấy.',
  tooLarge: 'Tệp quá lớn.',
  generic: 'Có lỗi xảy ra. Thử lại sau.',
  genreInUse: 'Thể loại đang được dùng, không thể xóa.',
  genreDuplicate: 'Tên thể loại đã tồn tại.',
  primaryArtist: 'Nghệ sĩ chính phải có trong danh sách nghệ sĩ.',
  shelfItems: 'Mục bị trùng hoặc không tồn tại.',
  imageType: 'Ảnh phải là JPEG hoặc PNG.',
  imageSize: 'Ảnh vượt quá 5 MB.',
} as const

export type Overrides = Partial<Record<number, string>>

export function messageFor(status: number, overrides: Overrides = {}): string {
  const specific = overrides[status]
  if (specific) return specific
  if (status === 401 || status === 403) return MSG.forbidden
  if (status === 400) return MSG.invalid
  if (status === 409) return MSG.conflict
  if (status === 404) return MSG.notFound
  if (status === 413) return MSG.tooLarge
  return MSG.generic
}

/** Error whose message is always one of the fixed strings above. */
export class AdminError extends Error {
  readonly status: number
  constructor(status: number, overrides?: Overrides) {
    super(messageFor(status, overrides))
    this.status = status
  }
}

/** Fixed copy for any thrown value; never the text of an unknown error. */
export const errorText = (e: unknown): string => (e instanceof AdminError ? e.message : MSG.generic)

async function call<T>(path: string, init: RequestInit = {}, overrides?: Overrides): Promise<T> {
  let res: Response
  try {
    res = await apiFetch(path, init)
  } catch {
    throw new AdminError(0)
  }
  if (!res.ok) throw new AdminError(res.status, overrides)
  if (res.status === 204) return undefined as T
  try {
    return (await res.json()) as T
  } catch {
    throw new AdminError(0)
  }
}

const sendJson = <T>(method: string, path: string, body: unknown, overrides?: Overrides) =>
  call<T>(path, { method, body: JSON.stringify(body) }, overrides)

export function listUrl(kind: ListKind, page: number, pageSize: number, q: string): string {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  const term = q.trim()
  if (term) params.set('q', term)
  return `/api/admin/${kind}?${params.toString()}`
}

export const fetchList = <T>(kind: ListKind, page: number, q = '', pageSize = PAGE_SIZE) =>
  call<Paged<T>>(listUrl(kind, page, pageSize, q))

const id = (v: string) => encodeURIComponent(v)

// Artists
export const createArtist = (body: { name: string; bio: string | null }) =>
  sendJson<AdminArtist>('POST', '/api/admin/artists', body)
export const patchArtist = (artistId: string, body: { name?: string; bio?: string; isVerified?: boolean; isHidden?: boolean }) =>
  sendJson<AdminArtist>('PATCH', `/api/admin/artists/${id(artistId)}`, body)

// Albums
export const createAlbum = (body: { title: string; artistId: string; releaseYear: number | null }) =>
  sendJson<AdminAlbum>('POST', '/api/admin/albums', body)
export const patchAlbum = (albumId: string, body: { title?: string; artistId?: string; releaseYear?: number; isHidden?: boolean }) =>
  sendJson<AdminAlbum>('PATCH', `/api/admin/albums/${id(albumId)}`, body)

// Genres
export const createGenre = (name: string) =>
  sendJson<AdminGenre>('POST', '/api/admin/genres', { name }, { 409: MSG.genreDuplicate })
export const renameGenre = (genreId: string, name: string) =>
  sendJson<AdminGenre>('PATCH', `/api/admin/genres/${id(genreId)}`, { name }, { 409: MSG.genreDuplicate })
export const deleteGenre = (genreId: string) =>
  call<void>(`/api/admin/genres/${id(genreId)}`, { method: 'DELETE' }, { 409: MSG.genreInUse })

// Tracks
export type TrackPatch = {
  title?: string; trackNumber?: number; albumId?: string; artistIds?: string[]; genreIds?: string[]; isHidden?: boolean
}
export const patchTrack = (trackId: string, body: TrackPatch) =>
  sendJson<AdminTrack>('PATCH', `/api/admin/tracks/${id(trackId)}`, body)

// Shelves
export const createShelf = (body: { title: string; position?: number }) =>
  sendJson<AdminShelf>('POST', '/api/admin/shelves', body)
export const patchShelf = (shelfId: string, body: { title?: string; position?: number }) =>
  sendJson<AdminShelf>('PATCH', `/api/admin/shelves/${id(shelfId)}`, body)
export const putShelfItems = (shelfId: string, items: { itemType: ShelfItemType; itemId: string }[]) =>
  sendJson<AdminShelf>('PUT', `/api/admin/shelves/${id(shelfId)}/items`, items, { 400: MSG.shelfItems })

// Images
export type ImageTarget = 'artist' | 'album' | 'genre'
const IMAGE_ROUTE: Record<ImageTarget, { segment: string; part: string; field: string }> = {
  artist: { segment: 'artists', part: 'image', field: 'image' },
  album: { segment: 'albums', part: 'cover', field: 'cover' },
  genre: { segment: 'genres', part: 'image', field: 'image' },
}

/** Client-side convenience check; the server validates the bytes. Null when acceptable. */
export function checkImage(file: File): string | null {
  const name = file.name.toLowerCase()
  const typeOk = ['image/jpeg', 'image/png'].includes(file.type) || (!file.type && /\.(jpe?g|png)$/.test(name))
  if (!typeOk || !/\.(jpe?g|png)$/.test(name)) return MSG.imageType
  if (file.size > MAX_IMAGE_BYTES) return MSG.imageSize
  return null
}

export function uploadImage(target: ImageTarget, targetId: string, file: File) {
  const route = IMAGE_ROUTE[target]
  const fd = new FormData()
  fd.append(route.field, file)
  return call<unknown>(`/api/admin/${route.segment}/${id(targetId)}/${route.part}`, { method: 'PUT', body: fd })
}
