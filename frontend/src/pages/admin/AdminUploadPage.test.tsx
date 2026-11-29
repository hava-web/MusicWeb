import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../../auth/api'
import { json, mockFetch } from '../../test/mockFetch'
import { renderWithProviders } from '../../test/renderWithProviders'
import { AdminRoute } from './AdminRoute'
import { AdminUploadPage } from './AdminUploadPage'

const admin = { id: 'u1', email: 'a@b.c', displayName: 'An', role: 'Admin' }
const ALBUM = '11111111-1111-1111-1111-111111111111'
const ARTIST = '22222222-2222-2222-2222-222222222222'
const GENRE = '33333333-3333-3333-3333-333333333333'

beforeEach(() => { resetCsrfToken(); vi.unstubAllGlobals(); window.history.replaceState(null, '', '/admin/upload') })

const routes = (upload?: () => Response) => ({
  'GET /api/auth/me': () => json(200, admin),
  'GET /api/auth/csrf': () => json(200, { token: 'x' }),
  'GET /api/admin/albums?page=1&pageSize=20&q=a': () => json(200, { page: 1, pageSize: 20, total: 1, items: [
    { id: ALBUM, title: 'Album A', artistId: ARTIST, artistName: 'Nghệ sĩ A', releaseYear: null, isHidden: false, hasCover: false, trackCount: 0 },
  ] }),
  'GET /api/admin/artists?page=1&pageSize=20&q=a': () => json(200, { page: 1, pageSize: 20, total: 1, items: [
    { id: ARTIST, name: 'Nghệ sĩ A', bio: null, isVerified: false, isHidden: false, hasImage: false, trackCount: 0, albumCount: 0 },
  ] }),
  'GET /api/admin/genres?page=1&pageSize=200': () => json(200, { page: 1, pageSize: 200, total: 1, items: [
    { id: GENRE, name: 'Rock', hasImage: false, trackCount: 0 },
  ] }),
  ...(upload ? { 'POST /api/admin/tracks': upload } : {}),
})

async function fill(file: File) {
  renderWithProviders(<AdminRoute><AdminUploadPage /></AdminRoute>)
  await screen.findByLabelText('Tên bài hát')
  await userEvent.type(screen.getByLabelText('Tên bài hát'), '  Bài mới ')
  await userEvent.upload(screen.getByLabelText('Tệp âm thanh'), file)
  await userEvent.type(screen.getByLabelText('Tìm album'), 'a')
  await userEvent.click(await screen.findByRole('button', { name: 'Chọn album Album A · Nghệ sĩ A' }))
  await userEvent.type(screen.getByLabelText('Tìm nghệ sĩ'), 'a')
  await userEvent.click(await screen.findByRole('button', { name: 'Chọn nghệ sĩ Nghệ sĩ A' }))
  await userEvent.click(await screen.findByRole('button', { name: 'Rock' }))
}

describe('AdminRoute', () => {
  it('AdminRoute_ListenerIsRedirected', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(200, { ...admin, role: 'Listener' }) })
    renderWithProviders(<AdminRoute><AdminUploadPage /></AdminRoute>)
    await waitFor(() => expect(window.location.pathname).toBe('/'))
    expect(screen.queryByLabelText('Tên bài hát')).toBeNull()
    expect(calls.map((c) => c.key)).toEqual(['GET /api/auth/me'])
  })

  it('AdminRoute_GuestGoesToLogin', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<AdminRoute><AdminUploadPage /></AdminRoute>)
    await waitFor(() => expect(window.location.pathname).toBe('/login'))
    expect(calls).toHaveLength(1)
  })
})

describe('UploadForm', () => {
  it('UploadForm_RejectsFileOver50MBBeforeRequest', async () => {
    const { calls } = mockFetch(routes(() => json(201, {})))
    const big = new File(['x'], 'big.mp3', { type: 'audio/mpeg' })
    Object.defineProperty(big, 'size', { value: 50 * 1024 * 1024 + 1 })
    await fill(big)
    await userEvent.click(screen.getByRole('button', { name: 'Tải lên' }))
    expect(await screen.findByText('Tệp âm thanh vượt quá 50 MB.')).toBeInTheDocument()
    expect(calls.some((c) => c.key === 'POST /api/admin/tracks')).toBe(false)
  })

  it('UploadForm_ShowsServerErrorForWrongFileType', async () => {
    mockFetch(routes(() => json(400, { message: 'Chỉ chấp nhận MP3 hoặc M4A (raw server text).' })))
    await fill(new File(['x'], 'fake.mp3', { type: 'audio/mpeg' }))
    await userEvent.click(screen.getByRole('button', { name: 'Tải lên' }))
    expect(await screen.findByText('Tệp không hợp lệ hoặc thiếu thông tin. Vui lòng kiểm tra lại.')).toBeInTheDocument()
    expect(screen.queryByText(/raw server text/)).toBeNull()
  })

  it('UploadForm_SendsMultipartWithCsrfAndResetsOnSuccess', async () => {
    const { calls } = mockFetch(routes(() => json(201, { id: 'track-9', title: 'Bài mới' })))
    await fill(new File(['x'], 'ok.mp3', { type: 'audio/mpeg' }))
    await userEvent.click(screen.getByRole('button', { name: 'Tải lên' }))
    expect(await screen.findByText(/Đã tải lên: Bài mới/)).toHaveTextContent('track-9')
    const post = calls.find((c) => c.key === 'POST /api/admin/tracks')!
    const headers = post.init!.headers as Record<string, string>
    expect(headers['X-XSRF-TOKEN']).toBe('x')
    expect(headers['Content-Type']).toBeUndefined()
    const body = post.init!.body as FormData
    expect(body.get('title')).toBe('Bài mới')
    expect(body.get('albumId')).toBe(ALBUM)
    expect(body.getAll('artistIds')).toEqual([ARTIST])
    expect(body.getAll('genreIds')).toEqual([GENRE])
    expect((body.get('file') as File).name).toBe('ok.mp3')
    expect((screen.getByLabelText('Tên bài hát') as HTMLInputElement).value).toBe('')
  })

  it('UploadForm_ShowsProgressAndBlocksDoubleSubmit', async () => {
    let release: (r: Response) => void = () => {}
    const pending = new Promise<Response>((r) => { release = r })
    const { calls } = mockFetch(routes(() => pending as unknown as Response))
    await fill(new File(['x'], 'ok.mp3', { type: 'audio/mpeg' }))
    const btn = screen.getByRole('button', { name: 'Tải lên' })
    await userEvent.click(btn)
    expect(await screen.findByText('Đang tải lên…')).toBeInTheDocument()
    expect(btn).toBeDisabled()
    await userEvent.click(btn)
    expect(calls.filter((c) => c.key === 'POST /api/admin/tracks')).toHaveLength(1)
    release(json(201, { id: 't', title: 'Bài mới' }))
    await screen.findByText(/Đã tải lên/)
  })

  it.each([[413, 'Tệp quá lớn.'], [403, 'Bạn không có quyền thực hiện thao tác này.'], [500, 'Có lỗi xảy ra. Thử lại sau.']])(
    'UploadForm_Status%i_ShowsFixedCopy', async (status, copy) => {
      mockFetch(routes(() => json(status, { message: 'raw' })))
      await fill(new File(['x'], 'ok.mp3', { type: 'audio/mpeg' }))
      await userEvent.click(screen.getByRole('button', { name: 'Tải lên' }))
      expect(await screen.findByText(copy)).toBeInTheDocument()
    })
})
