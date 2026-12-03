import { apiFetch } from '../auth/api'
import type { PlayableTrack } from '../player/PlayerContext'

export type TrackDto = {
  id: string; title: string; artistId: string; artistName: string; albumId: string; albumTitle: string
  coverUrl: string | null; durationMs: number; playsCount: number
}
export type AlbumSummaryDto = {
  id: string; title: string; artistId: string; artistName: string; releaseYear: number | null; coverUrl: string | null
}
export type ArtistSummaryDto = { id: string; name: string; isVerified: boolean; imageUrl: string | null }
export type SearchResponse = { tracks: TrackDto[]; albums: AlbumSummaryDto[]; artists: ArtistSummaryDto[] }
export type ArtistPageDto = {
  id: string; name: string; bio: string | null; isVerified?: boolean; imageUrl?: string | null; topTracks: TrackDto[]; albums: AlbumSummaryDto[]
}
export type AlbumPageDto = {
  id: string; title: string; artistId: string; artistName: string; releaseYear: number | null; coverUrl?: string | null
  tracks: TrackDto[]
}
export type ShelfItemDto = {
  type: 'track' | 'album' | 'artist'; id: string; title: string; subtitle: string | null; imageUrl: string | null
  artistId: string | null; artistName: string | null; albumId: string | null; albumTitle: string | null; durationMs: number | null
}
export type GenreDto = { id: string; name: string; hasImage: boolean; imageUrl: string | null }
export type ShelfDto = { id: string; title: string; items: ShelfItemDto[] }
export type HomeResponse = { shelves: ShelfDto[] }

async function get<T>(path: string): Promise<T> {
  const res = await apiFetch(path)
  if (!res.ok) throw new Error(String(res.status))
  return (await res.json()) as T
}

export const fetchGenres = (all = false) => get<GenreDto[]>(all ? '/api/genres?all=true' : '/api/genres')
export type PagedTracks = { items: TrackDto[]; page: number; pageSize: number; total: number }
export const GENRE_PAGE_SIZE = 20
export const fetchGenreTracks = (id: string, page: number) =>
  get<PagedTracks>(`/api/genres/${encodeURIComponent(id)}/tracks?page=${page}&pageSize=${GENRE_PAGE_SIZE}`)
export const genreImage = (g: GenreDto): string | null => g.imageUrl ?? (g.hasImage ? `/api/images/genre/${g.id}` : null)
export type HomeFilter = 'all' | 'new' | 'chart'
export const fetchHome = (filter: HomeFilter = 'all') => get<HomeResponse>(`/api/home?filter=${filter}`)
export const fetchSearch = (q: string) => get<SearchResponse>(`/api/search?q=${encodeURIComponent(q)}`)
export const fetchArtist = (id: string) => get<ArtistPageDto>(`/api/artists/${encodeURIComponent(id)}`)
export const fetchAlbum = (id: string) => get<AlbumPageDto>(`/api/albums/${encodeURIComponent(id)}`)

export async function fetchFollowing(artistId: string): Promise<boolean> {
  return (await get<{ active: boolean }>(`/api/me/follows/${encodeURIComponent(artistId)}`)).active
}

export async function fetchSaved(albumId: string): Promise<boolean> {
  return (await get<{ active: boolean }>(`/api/me/saved-albums/${encodeURIComponent(albumId)}`)).active
}

export async function setSaved(albumId: string, save: boolean): Promise<void> {
  const res = await apiFetch(`/api/me/saved-albums/${encodeURIComponent(albumId)}`, { method: save ? 'PUT' : 'DELETE' })
  if (!res.ok) throw new Error(String(res.status))
}

export const isNotFound = (e: unknown): boolean => e instanceof Error && e.message === '404'

export async function setFollowing(artistId: string, follow: boolean): Promise<void> {
  const res = await apiFetch(`/api/me/follows/${encodeURIComponent(artistId)}`, { method: follow ? 'PUT' : 'DELETE' })
  if (!res.ok) throw new Error(String(res.status))
}

/** The catalog only returns visible tracks, so every track it returns is playable. */
export const toPlayable = (
  t: Pick<TrackDto, 'id' | 'title' | 'artistName' | 'durationMs'> & Partial<Pick<TrackDto, 'artistId' | 'coverUrl'>>,
): PlayableTrack => ({
  id: t.id, title: t.title, artistName: t.artistName, durationMs: t.durationMs, isAvailable: true,
  artistId: t.artistId, coverUrl: t.coverUrl ?? null,
})
