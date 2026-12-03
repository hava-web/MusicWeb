import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import type { ReactElement } from 'react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../../auth/api'
import { json, mockFetch, type Route } from '../../test/mockFetch'
import { renderWithProviders } from '../../test/renderWithProviders'
import { AdminRoute } from './AdminRoute'
import { AdminLayout } from './AdminCommon'
import { AdminArtistsPage } from './AdminArtistsPage'
import { AdminAlbumsPage } from './AdminAlbumsPage'
import { AdminGenresPage } from './AdminGenresPage'
import { AdminTracksPage } from './AdminTracksPage'
import { AdminShelvesPage } from './AdminShelvesPage'

const admin = { id: 'u1', email: 'a@b.c', displayName: 'An', role: 'Admin' }
const ARTIST = '22222222-2222-2222-2222-222222222222'
const ARTIST2 = '44444444-4444-4444-4444-444444444444'
const ALBUM = '11111111-1111-1111-1111-111111111111'
const GENRE = '33333333-3333-3333-3333-333333333333'
const TRACK = '55555555-5555-5555-5555-555555555555'
const SHELF = '66666666-6666-6666-6666-666666666666'

const page = <T,>(items: T[]) => ({ items, page: 1, pageSize: 50, total: items.length })
const artist = (over: object = {}) => ({
  id: ARTIST, name: 'Nghệ sĩ A', bio: null, isVerified: false, isHidden: false, hasImage: false, trackCount: 2, albumCount: 1, ...over,
})

beforeEach(() => { resetCsrfToken(); vi.unstubAllGlobals(); window.history.replaceState(null, '', '/admin/artists') })

function setup(ui: ReactElement, routes: Record<string, Route>) {
  const mock = mockFetch({
    'GET /api/auth/me': () => json(200, admin),
    'GET /api/auth/csrf': () => json(200, { token: 'x' }),
    ...routes,
  })
  renderWithProviders(<AdminRoute><AdminLayout>{ui}</AdminLayout></AdminRoute>)
  return mock
}
const bodyOf = (calls: { key: string; init?: RequestInit }[], key: string) =>
  JSON.parse(String(calls.find((c) => c.key === key)!.init!.body))

describe('AdminRoute and navigation', () => {
  it('Admin_Listener_NoAdminRequest', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(200, { ...admin, role: 'Listener' }) })
    renderWithProviders(<AdminRoute><AdminLayout><AdminArtistsPage /></AdminLayout></AdminRoute>)
    await waitFor(() => expect(window.location.pathname).toBe('/'))
    expect(calls.map((c) => c.key)).toEqual(['GET /api/auth/me'])
    expect(screen.queryByRole('navigation', { name: 'Quản trị' })).toBeNull()
  })

  it('Admin_Guest_GoesToLoginWithoutAdminRequest', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<AdminRoute><AdminLayout><AdminTracksPage /></AdminLayout></AdminRoute>)
    await waitFor(() => expect(window.location.pathname).toBe('/login'))
    expect(calls.map((c) => c.key)).toEqual(['GET /api/auth/me'])
  })

  it('Admin_Nav_HasAllSections', async () => {
    setup(<AdminArtistsPage />, { 'GET /api/admin/artists?page=1&pageSize=50': () => json(200, page([])) })
    const nav = await screen.findByRole('navigation', { name: 'Quản trị' })
    const links = within(nav).getAllByRole('link').map((a) => [a.textContent, a.getAttribute('href')])
    expect(links).toEqual([
      ['Nghệ sĩ', '/admin/artists'], ['Album', '/admin/albums'], ['Thể loại', '/admin/genres'],
      ['Bài hát', '/admin/tracks'], ['Shelf', '/admin/shelves'], ['Tải lên', '/admin/upload'],
    ])
    expect(within(nav).getByRole('link', { name: 'Nghệ sĩ' })).toHaveAttribute('aria-current', 'page')
  })
})

describe('Artists', () => {
  it('Artists_Create_PostsAndRefreshesList', async () => {
    let created = false
    const { calls } = setup(<AdminArtistsPage />, {
      'GET /api/admin/artists?page=1&pageSize=50': () => json(200, page(created ? [artist({ name: 'Nghệ sĩ mới' })] : [])),
      'POST /api/admin/artists': () => { created = true; return json(201, artist({ name: 'Nghệ sĩ mới' })) },
    })
    expect(await screen.findByText('Chưa có nghệ sĩ nào.')).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Tên nghệ sĩ'), '  Nghệ sĩ mới ')
    await userEvent.type(screen.getByLabelText('Giới thiệu'), 'Giới thiệu ngắn')
    await userEvent.click(screen.getByRole('button', { name: 'Tạo nghệ sĩ' }))
    expect(await screen.findByRole('cell', { name: 'Nghệ sĩ mới' })).toBeInTheDocument()
    const post = calls.find((c) => c.key === 'POST /api/admin/artists')!
    expect((post.init!.headers as Record<string, string>)['X-XSRF-TOKEN']).toBe('x')
    expect(bodyOf(calls, 'POST /api/admin/artists')).toEqual({ name: 'Nghệ sĩ mới', bio: 'Giới thiệu ngắn' })
    expect(calls.filter((c) => c.key === 'GET /api/admin/artists?page=1&pageSize=50')).toHaveLength(2)
  })

  it('Artists_ListShowsColumnsAndSearchUsesQ', async () => {
    const { calls } = setup(<AdminArtistsPage />, {
      'GET /api/admin/artists?page=1&pageSize=50': () => json(200, page([artist({ isVerified: true, hasImage: true })])),
      'GET /api/admin/artists?page=1&pageSize=50&q=b': () => json(200, page([])),
    })
    const table = await screen.findByRole('table')
    expect(within(table).getAllByRole('columnheader').map((h) => h.textContent)).toEqual(
      ['Ảnh', 'Tên', 'Đã xác minh', 'Ẩn', 'Có ảnh', 'Bài hát', 'Album', 'Thao tác'])
    await userEvent.type(screen.getByLabelText('Tìm nghệ sĩ'), 'b')
    await waitFor(() => expect(calls.some((c) => c.key === 'GET /api/admin/artists?page=1&pageSize=50&q=b')).toBe(true))
  })

  it('Artists_Edit_PatchesTogglesAndText', async () => {
    const { calls } = setup(<AdminArtistsPage />, {
      'GET /api/admin/artists?page=1&pageSize=50': () => json(200, page([artist()])),
      [`PATCH /api/admin/artists/${ARTIST}`]: () => json(200, artist({ isVerified: true })),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa nghệ sĩ Nghệ sĩ A' }))
    await userEvent.click(screen.getByLabelText('Đã xác minh'))
    await userEvent.click(screen.getByLabelText('Ẩn nghệ sĩ'))
    await userEvent.click(screen.getByRole('button', { name: 'Lưu nghệ sĩ' }))
    expect(await screen.findByText('Đã lưu.')).toBeInTheDocument()
    expect(bodyOf(calls, `PATCH /api/admin/artists/${ARTIST}`)).toEqual({ name: 'Nghệ sĩ A', bio: '', isVerified: true, isHidden: true })
  })

  it('Artists_ImageUpload_SendsFormDataWithImageField', async () => {
    const { calls } = setup(<AdminArtistsPage />, {
      'GET /api/admin/artists?page=1&pageSize=50': () => json(200, page([artist()])),
      [`PUT /api/admin/artists/${ARTIST}/image`]: () => json(200, artist({ hasImage: true })),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa nghệ sĩ Nghệ sĩ A' }))
    const png = new File(['x'], 'a.png', { type: 'image/png' })
    await userEvent.upload(screen.getByLabelText('Ảnh nghệ sĩ'), png)
    await userEvent.click(screen.getByRole('button', { name: 'Tải ảnh lên' }))
    expect(await screen.findByText('Đã tải ảnh lên.')).toBeInTheDocument()
    const put = calls.find((c) => c.key === `PUT /api/admin/artists/${ARTIST}/image`)!
    const body = put.init!.body as FormData
    expect(body).toBeInstanceOf(FormData)
    expect([...body.keys()]).toEqual(['image'])
    expect((body.get('image') as File).name).toBe('a.png')
    const headers = put.init!.headers as Record<string, string>
    expect(headers['X-XSRF-TOKEN']).toBe('x')
    expect(headers['Content-Type']).toBeUndefined()
  })

  it('Artists_ImageUpload_RejectsWrongTypeAndSizeBeforeRequest', async () => {
    const { calls } = setup(<AdminArtistsPage />, {
      'GET /api/admin/artists?page=1&pageSize=50': () => json(200, page([artist()])),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa nghệ sĩ Nghệ sĩ A' }))
    const user = userEvent.setup({ applyAccept: false })
    await user.upload(screen.getByLabelText('Ảnh nghệ sĩ'), new File(['x'], 'a.gif', { type: 'image/gif' }))
    await user.click(screen.getByRole('button', { name: 'Tải ảnh lên' }))
    expect(await screen.findByText('Ảnh phải là JPEG hoặc PNG.')).toBeInTheDocument()
    const big = new File(['x'], 'a.jpg', { type: 'image/jpeg' })
    Object.defineProperty(big, 'size', { value: 5 * 1024 * 1024 + 1 })
    await user.upload(screen.getByLabelText('Ảnh nghệ sĩ'), big)
    await user.click(screen.getByRole('button', { name: 'Tải ảnh lên' }))
    expect(await screen.findByText('Ảnh vượt quá 5 MB.')).toBeInTheDocument()
    expect(calls.some((c) => c.key.startsWith('PUT '))).toBe(false)
  })

  it('Artists_ServerErrorText_NeverRendered', async () => {
    setup(<AdminArtistsPage />, {
      'GET /api/admin/artists?page=1&pageSize=50': () => new Response('stack trace', { status: 500 }),
    })
    expect(await screen.findByText('Có lỗi xảy ra. Thử lại sau.')).toBeInTheDocument()
    expect(screen.queryByText(/stack trace/)).toBeNull()
  })

  it.each([
    [400, 'Thông tin chưa hợp lệ. Vui lòng kiểm tra lại.'],
    [403, 'Bạn không có quyền thực hiện thao tác này.'],
    [404, 'Không tìm thấy.'],
    [409, 'Dữ liệu bị trùng hoặc đang được dùng.'],
    [500, 'Có lỗi xảy ra. Thử lại sau.'],
  ])('Artists_CreateStatus%i_ShowsFixedCopy', async (status, copy) => {
    setup(<AdminArtistsPage />, {
      'GET /api/admin/artists?page=1&pageSize=50': () => json(200, page([])),
      'POST /api/admin/artists': () => json(status, { message: 'raw server text' }),
    })
    await userEvent.type(await screen.findByLabelText('Tên nghệ sĩ'), 'X')
    await userEvent.click(screen.getByRole('button', { name: 'Tạo nghệ sĩ' }))
    expect(await screen.findByText(copy)).toBeInTheDocument()
    expect(screen.queryByText(/raw server text/)).toBeNull()
  })
})

describe('Albums', () => {
  it('Albums_Create_PicksArtistFromAdminSearch', async () => {
    const { calls } = setup(<AdminAlbumsPage />, {
      'GET /api/admin/albums?page=1&pageSize=50': () => json(200, page([])),
      'GET /api/admin/artists?page=1&pageSize=20&q=a': () => json(200, page([artist()])),
      'POST /api/admin/albums': () => json(201, {}),
    })
    await userEvent.type(await screen.findByLabelText('Tên album'), 'Album mới')
    await userEvent.type(screen.getByLabelText('Tìm nghệ sĩ'), 'a')
    await userEvent.click(await screen.findByRole('button', { name: 'Chọn nghệ sĩ Nghệ sĩ A' }))
    await userEvent.type(screen.getByLabelText('Năm phát hành'), '2024')
    await userEvent.click(screen.getByRole('button', { name: 'Tạo album' }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/admin/albums')).toBe(true))
    expect(bodyOf(calls, 'POST /api/admin/albums')).toEqual({ title: 'Album mới', artistId: ARTIST, releaseYear: 2024 })
  })

  it('Albums_Cover_SendsCoverField', async () => {
    const album = { id: ALBUM, title: 'Album A', artistId: ARTIST, artistName: 'Nghệ sĩ A', releaseYear: null, isHidden: false, hasCover: false, trackCount: 0 }
    const { calls } = setup(<AdminAlbumsPage />, {
      'GET /api/admin/albums?page=1&pageSize=50': () => json(200, page([album])),
      [`PUT /api/admin/albums/${ALBUM}/cover`]: () => json(200, album),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa album Album A' }))
    await userEvent.upload(screen.getByLabelText('Ảnh bìa'), new File(['x'], 'c.jpg', { type: 'image/jpeg' }))
    await userEvent.click(screen.getByRole('button', { name: 'Tải ảnh lên' }))
    await screen.findByText('Đã tải ảnh lên.')
    const body = calls.find((c) => c.key === `PUT /api/admin/albums/${ALBUM}/cover`)!.init!.body as FormData
    expect([...body.keys()]).toEqual(['cover'])
  })
})

describe('Genres', () => {
  const genres = () => json(200, page([{ id: GENRE, name: 'Rock', hasImage: false, trackCount: 3 }]))

  it('Genres_Delete409_ShowsInUseCopy', async () => {
    setup(<AdminGenresPage />, {
      'GET /api/admin/genres?page=1&pageSize=50': genres,
      [`DELETE /api/admin/genres/${GENRE}`]: () => json(409, { message: 'raw server text' }),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Xóa thể loại Rock' }))
    await userEvent.click(screen.getByRole('button', { name: 'Xác nhận xóa thể loại Rock' }))
    expect(await screen.findByText('Thể loại đang được dùng, không thể xóa.')).toBeInTheDocument()
    expect(screen.queryByText(/raw server text/)).toBeNull()
  })

  it('Genres_Create_RejectsTooLongNameBeforeRequest', async () => {
    const { calls } = setup(<AdminGenresPage />, { 'GET /api/admin/genres?page=1&pageSize=50': genres })
    const input = await screen.findByLabelText('Tên thể loại')
    input.removeAttribute('maxLength')
    await userEvent.type(input, 'x'.repeat(51))
    await userEvent.click(screen.getByRole('button', { name: 'Tạo thể loại' }))
    expect(await screen.findByText('Thông tin chưa hợp lệ. Vui lòng kiểm tra lại.')).toBeInTheDocument()
    expect(calls.some((c) => c.key === 'POST /api/admin/genres')).toBe(false)
  })

  it('Genres_Rename_PatchesTrimmedName', async () => {
    const { calls } = setup(<AdminGenresPage />, {
      'GET /api/admin/genres?page=1&pageSize=50': genres,
      [`PATCH /api/admin/genres/${GENRE}`]: () => json(200, {}),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa thể loại Rock' }))
    const name = screen.getByLabelText('Tên mới')
    await userEvent.clear(name)
    await userEvent.type(name, ' Pop ')
    await userEvent.click(screen.getByRole('button', { name: 'Đổi tên' }))
    await waitFor(() => expect(calls.some((c) => c.key === `PATCH /api/admin/genres/${GENRE}`)).toBe(true))
    expect(bodyOf(calls, `PATCH /api/admin/genres/${GENRE}`)).toEqual({ name: 'Pop' })
  })
})

describe('Tracks', () => {
  const track = {
    id: TRACK, title: 'Bài A', trackNumber: 1, albumId: ALBUM, albumTitle: 'Album A', artistId: ARTIST, artistName: 'Nghệ sĩ A',
    artistIds: [ARTIST, ARTIST2], genreIds: [GENRE], durationMs: 1000, playsCount: 5, isHidden: false, isDeleted: true,
  }
  const routes = (patch?: Route) => ({
    'GET /api/admin/tracks?page=1&pageSize=50': () => json(200, page([track])),
    'GET /api/admin/genres?page=1&pageSize=200': () => json(200, page([
      { id: GENRE, name: 'Rock', hasImage: false, trackCount: 1 },
      { id: '77777777-7777-7777-7777-777777777777', name: 'Pop', hasImage: false, trackCount: 0 },
    ])),
    ...(patch ? { [`PATCH /api/admin/tracks/${TRACK}`]: patch } : {}),
  })

  it('Tracks_RemovingPrimaryArtist_ShowsFixedCopyWithoutPatch', async () => {
    const { calls } = setup(<AdminTracksPage />, routes(() => json(400, { message: 'artistIds phải chứa nghệ sĩ chính' })))
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa bài hát Bài A' }))
    await userEvent.click(screen.getByRole('button', { name: 'Bỏ nghệ sĩ Nghệ sĩ A' }))
    await userEvent.click(screen.getByRole('button', { name: 'Lưu bài hát' }))
    expect(await screen.findByText('Nghệ sĩ chính phải có trong danh sách nghệ sĩ.')).toBeInTheDocument()
    expect(calls.some((c) => c.key.startsWith('PATCH '))).toBe(false)
    expect(screen.queryByText(/nghệ sĩ chính$/)).toBeNull()
  })

  it('Tracks_ServerValidation400_ShowsFixedCopy', async () => {
    setup(<AdminTracksPage />, routes(() => json(400, { message: 'raw server text' })))
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa bài hát Bài A' }))
    await userEvent.click(screen.getByRole('button', { name: 'Lưu bài hát' }))
    expect(await screen.findByText('Thông tin chưa hợp lệ. Vui lòng kiểm tra lại.')).toBeInTheDocument()
    expect(screen.queryByText(/raw server text/)).toBeNull()
  })

  it('Tracks_ListShowsDeletedFlag_AndPatchSendsChanges', async () => {
    const { calls } = setup(<AdminTracksPage />, routes(() => json(200, track)))
    const row = (await screen.findByRole('cell', { name: 'Bài A' })).closest('tr')!
    expect(within(row).getAllByRole('cell').map((c) => c.textContent)).toContain('Đã xóa')
    await userEvent.click(within(row).getByRole('button', { name: 'Sửa bài hát Bài A' }))
    await userEvent.click(await screen.findByRole('button', { name: 'Pop' }))
    await userEvent.click(screen.getByLabelText('Ẩn bài hát'))
    await userEvent.click(screen.getByRole('button', { name: 'Lưu bài hát' }))
    await screen.findByText('Đã lưu.')
    expect(bodyOf(calls, `PATCH /api/admin/tracks/${TRACK}`)).toEqual({
      title: 'Bài A', trackNumber: 1, isHidden: true, genreIds: [GENRE, '77777777-7777-7777-7777-777777777777'],
    })
  })
})

describe('Shelves', () => {
  const shelf = {
    id: SHELF, title: 'Nổi bật', position: 0, items: [
      { itemType: 'Track', itemId: TRACK, position: 0, title: 'Bài A' },
      { itemType: 'Album', itemId: ALBUM, position: 1, title: 'Album A' },
    ],
  }
  const routes = (put?: Route) => ({
    'GET /api/admin/shelves?page=1&pageSize=50': () => json(200, page([shelf])),
    'GET /api/admin/artists?page=1&pageSize=20&q=n': () => json(200, page([artist()])),
    ...(put ? { [`PUT /api/admin/shelves/${SHELF}/items`]: put } : {}),
  })

  it('Shelves_SaveItems_PutsFullOrderedList', async () => {
    const { calls } = setup(<AdminShelvesPage />, routes(() => json(200, shelf)))
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa shelf Nổi bật' }))
    await userEvent.click(screen.getByRole('button', { name: 'Đưa Album A lên' }))
    await userEvent.selectOptions(screen.getByLabelText('Loại mục'), 'Artist')
    await userEvent.type(screen.getByLabelText('Tìm mục'), 'n')
    await userEvent.click(await screen.findByRole('button', { name: 'Chọn mục Nghệ sĩ A' }))
    await userEvent.click(screen.getByRole('button', { name: 'Lưu danh sách' }))
    await screen.findByText('Đã lưu danh sách.')
    expect(bodyOf(calls, `PUT /api/admin/shelves/${SHELF}/items`)).toEqual([
      { itemType: 'Album', itemId: ALBUM },
      { itemType: 'Track', itemId: TRACK },
      { itemType: 'Artist', itemId: ARTIST },
    ])
  })

  it('Shelves_RemoveItem_AndServer400_ShowsItemsCopy', async () => {
    const { calls } = setup(<AdminShelvesPage />, routes(() => json(400, { message: 'raw server text' })))
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa shelf Nổi bật' }))
    await userEvent.click(screen.getByRole('button', { name: 'Bỏ Bài A' }))
    await userEvent.click(screen.getByRole('button', { name: 'Lưu danh sách' }))
    expect(await screen.findByText('Mục bị trùng hoặc không tồn tại.')).toBeInTheDocument()
    expect(screen.queryByText(/raw server text/)).toBeNull()
    expect(bodyOf(calls, `PUT /api/admin/shelves/${SHELF}/items`)).toEqual([{ itemType: 'Album', itemId: ALBUM }])
  })

  it('Shelves_DuplicateItem_ShowsCopyWithoutAdding', async () => {
    setup(<AdminShelvesPage />, {
      ...routes(),
      'GET /api/admin/albums?page=1&pageSize=20&q=a': () => json(200, page([
        { id: ALBUM, title: 'Album A', artistId: ARTIST, artistName: 'Nghệ sĩ A', releaseYear: null, isHidden: false, hasCover: false, trackCount: 0 },
      ])),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Sửa shelf Nổi bật' }))
    await userEvent.selectOptions(screen.getByLabelText('Loại mục'), 'Album')
    await userEvent.type(screen.getByLabelText('Tìm mục'), 'a')
    await userEvent.click(await screen.findByRole('button', { name: 'Chọn mục Album A · Nghệ sĩ A' }))
    expect(await screen.findByText('Mục bị trùng hoặc không tồn tại.')).toBeInTheDocument()
    expect(screen.getAllByRole('button', { name: /^Bỏ / })).toHaveLength(2)
  })

  it('Shelves_CreateAndPatch', async () => {
    const { calls } = setup(<AdminShelvesPage />, {
      ...routes(),
      'POST /api/admin/shelves': () => json(201, shelf),
      [`PATCH /api/admin/shelves/${SHELF}`]: () => json(200, shelf),
    })
    await userEvent.type(await screen.findByLabelText('Tiêu đề shelf'), 'Mới phát hành')
    await userEvent.type(screen.getByLabelText('Vị trí'), '2')
    await userEvent.click(screen.getByRole('button', { name: 'Tạo shelf' }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/admin/shelves')).toBe(true))
    expect(bodyOf(calls, 'POST /api/admin/shelves')).toEqual({ title: 'Mới phát hành', position: 2 })

    await userEvent.click(screen.getByRole('button', { name: 'Sửa shelf Nổi bật' }))
    const pos = screen.getByLabelText('Vị trí mới')
    await userEvent.clear(pos)
    await userEvent.type(pos, '5')
    await userEvent.click(screen.getByRole('button', { name: 'Lưu shelf' }))
    await waitFor(() => expect(calls.some((c) => c.key === `PATCH /api/admin/shelves/${SHELF}`)).toBe(true))
    expect(bodyOf(calls, `PATCH /api/admin/shelves/${SHELF}`)).toEqual({ title: 'Nổi bật', position: 5 })
  })
})

describe('Admin images', () => {
  it('Albums_CreateWithCover_UploadsCoverAfterCreate', async () => {
    const created = { id: ALBUM, title: 'Album mới', artistId: ARTIST, artistName: 'Nghệ sĩ A', releaseYear: null, isHidden: false, hasCover: false, trackCount: 0 }
    const { calls } = setup(<AdminAlbumsPage />, {
      'GET /api/admin/albums?page=1&pageSize=50': () => json(200, page([])),
      'GET /api/admin/artists?page=1&pageSize=20&q=a': () => json(200, page([artist()])),
      'POST /api/admin/albums': () => json(201, created),
      [`PUT /api/admin/albums/${ALBUM}/cover`]: () => json(200, created),
    })
    await userEvent.type(await screen.findByLabelText('Tên album'), 'Album mới')
    await userEvent.type(screen.getByLabelText('Tìm nghệ sĩ'), 'a')
    await userEvent.click(await screen.findByRole('button', { name: 'Chọn nghệ sĩ Nghệ sĩ A' }))
    await userEvent.type(screen.getByLabelText('Năm phát hành'), '2024')
    await userEvent.upload(screen.getByLabelText('Ảnh bìa (tùy chọn)'), new File(['x'], 'c.jpg', { type: 'image/jpeg' }))
    await userEvent.click(screen.getByRole('button', { name: 'Tạo album' }))
    await waitFor(() => expect(calls.some((c) => c.key === `PUT /api/admin/albums/${ALBUM}/cover`)).toBe(true))
  })

  it('Albums_Image_OpensImageOnlyPanelWithUpload', async () => {
    const album = { id: ALBUM, title: 'Album A', artistId: ARTIST, artistName: 'Nghệ sĩ A', releaseYear: null, isHidden: false, hasCover: true, trackCount: 0 }
    setup(<AdminAlbumsPage />, {
      'GET /api/admin/albums?page=1&pageSize=50': () => json(200, page([album])),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Ảnh album Album A' }))
    expect(await screen.findByRole('heading', { name: 'Ảnh bìa: Album A' })).toBeInTheDocument()
    expect(screen.getByLabelText('Chọn ảnh bìa mới')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Lưu album' })).not.toBeInTheDocument()
  })

  it('Artists_Thumbnail_UsesImageUrlWhenHasImage', async () => {
    setup(<AdminArtistsPage />, {
      'GET /api/admin/artists?page=1&pageSize=50': () => json(200, page([artist({ hasImage: true })])),
    })
    const table = await screen.findByRole('table')
    await waitFor(() => expect(table.querySelector('img')).not.toBeNull())
    expect(table.querySelector('img')).toHaveAttribute('src', expect.stringMatching(new RegExp(`^/api/images/artist/${ARTIST}\\?v=`)))
  })
})
