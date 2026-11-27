import { apiFetch } from '../../auth/api'

export const MAX_AUDIO_BYTES = 50 * 1024 * 1024
export const MAX_COVER_BYTES = 5 * 1024 * 1024
export const AUDIO_EXTENSIONS = ['.mp3', '.m4a']
export const COVER_EXTENSIONS = ['.jpg', '.jpeg', '.png']

export const ERR_BAD = 'Tệp không hợp lệ hoặc thiếu thông tin. Vui lòng kiểm tra lại.'
export const ERR_TOO_LARGE = 'Tệp quá lớn.'
export const ERR_FORBIDDEN = 'Bạn không có quyền thực hiện thao tác này.'
export const ERR_GENERIC = 'Có lỗi xảy ra. Thử lại sau.'

export type UploadInput = {
  file: File; cover: File | null; title: string; albumId: string
  artistIds: string[]; genreIds: string[]; trackNumber: string
}
export type UploadResult = { ok: true; id: string; title: string } | { ok: false; message: string }

export const hasExtension = (name: string, allowed: string[]) => allowed.some((e) => name.toLowerCase().endsWith(e))

/** Fixed copy by status; the server body is never shown. */
function errorFor(status: number): string {
  if (status === 400) return ERR_BAD
  if (status === 413) return ERR_TOO_LARGE
  if (status === 401 || status === 403) return ERR_FORBIDDEN
  return ERR_GENERIC
}

export async function uploadTrack(input: UploadInput): Promise<UploadResult> {
  const fd = new FormData()
  fd.append('file', input.file)
  if (input.cover) fd.append('cover', input.cover)
  fd.append('title', input.title)
  fd.append('albumId', input.albumId)
  input.artistIds.forEach((id) => fd.append('artistIds', id))
  input.genreIds.forEach((id) => fd.append('genreIds', id))
  if (input.trackNumber.trim()) fd.append('trackNumber', input.trackNumber.trim())
  try {
    const res = await apiFetch('/api/admin/tracks', { method: 'POST', body: fd })
    if (!res.ok) return { ok: false, message: errorFor(res.status) }
    const dto = (await res.json()) as { id: string; title: string }
    return { ok: true, id: dto.id, title: dto.title ?? input.title }
  } catch {
    return { ok: false, message: ERR_GENERIC }
  }
}
