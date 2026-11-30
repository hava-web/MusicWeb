import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { ComponentProps } from 'react'
import * as dnd from '@dnd-kit/core'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { LibraryPage } from './LibraryPage'
import { PlaylistPage } from './PlaylistPage'

const dndProps: { current: ComponentProps<typeof dnd.DndContext> | null } = { current: null }
vi.mock('@dnd-kit/core', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@dnd-kit/core')>()
  return {
    ...actual,
    DndContext: (props: ComponentProps<typeof actual.DndContext>) => {
      dndProps.current = props
      return <actual.DndContext {...props} />
    },
  }
})

const me = { id: 'u1', email: 'a@b.c', displayName: 'An', role: 'user' }
const track = (id: string, position: number, available = true) => ({
  trackId: id, position, isAvailable: available,
  title: available ? `Bài ${id}` : null, artistId: available ? 'ar' : null, artistName: available ? 'Nghệ sĩ' : null,
  albumId: null, albumTitle: null, coverKey: null, durationMs: available ? 60000 : null,
})
const playlist = (tracks: ReturnType<typeof track>[]) => ({ id: 'p1', name: 'Yêu thích', createdAt: '2026-01-01T00:00:00Z', tracks })
const LIMIT = 'Đã đạt giới hạn. Vui lòng xóa bớt để thêm mới.'

beforeEach(() => {
  resetCsrfToken()
  vi.unstubAllGlobals()
  window.history.replaceState(null, '', '/')
  dndProps.current = null
})

describe('PlaylistPage', () => {
  it('PlaylistPage_UnavailableTrack_ShowsGreyedRowWithoutCrash', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/me/playlists/p1': () => json(200, playlist([track('t1', 0), track('t2', 1, false)])),
    })
    renderWithProviders(<PlaylistPage id="p1" />)
    expect(await screen.findByText('Bài t1')).toBeInTheDocument()
    const row = screen.getByText('Không khả dụng', { selector: '.track__artist' }).closest('li')!
    expect(row).toHaveClass('track--unavailable')
    expect(within(row).getByRole('button', { name: /^Phát/ })).toBeDisabled()
    expect(within(row).getByRole('button', { name: /Xóa .* khỏi playlist/ })).toBeEnabled()
  })

  it('PlaylistPage_DragReorder_CallsOrderEndpoint', async () => {
    const { calls } = mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/auth/csrf': () => json(200, { token: 'x' }),
      'GET /api/me/playlists/p1': () => json(200, playlist([track('t1', 0), track('t2', 1), track('t3', 2)])),
      'PUT /api/me/playlists/p1/order': () => json(204),
    })
    renderWithProviders(<PlaylistPage id="p1" />)
    await screen.findByText('Bài t1')
    await act(async () => { await dndProps.current!.onDragEnd!({ active: { id: 't1' }, over: { id: 't3' } } as never) })
    await waitFor(() => expect(calls.some((c) => c.key === 'PUT /api/me/playlists/p1/order')).toBe(true))
    const put = calls.find((c) => c.key === 'PUT /api/me/playlists/p1/order')!
    expect(JSON.parse(put.init!.body as string)).toEqual({ trackIds: ['t2', 't3', 't1'] })
    expect(screen.getAllByRole('listitem').map((li) => li.querySelector('.track__title')?.textContent)).toEqual(['Bài t2', 'Bài t3', 'Bài t1'])
  })

  it('PlaylistPage_DragReorder_FailureRevertsAndShowsCopy', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/auth/csrf': () => json(200, { token: 'x' }),
      'GET /api/me/playlists/p1': () => json(200, playlist([track('t1', 0), track('t2', 1)])),
      'PUT /api/me/playlists/p1/order': () => json(500),
    })
    renderWithProviders(<PlaylistPage id="p1" />)
    await screen.findByText('Bài t1')
    await act(async () => { await dndProps.current!.onDragEnd!({ active: { id: 't1' }, over: { id: 't2' } } as never) })
    expect(await screen.findByText('Không thể lưu thứ tự. Thử lại sau.')).toBeInTheDocument()
    expect(screen.getAllByRole('listitem').map((li) => li.querySelector('.track__title')?.textContent)).toEqual(['Bài t1', 'Bài t2'])
  })

  it('PlaylistPage_RegistersKeyboardSensor', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/me/playlists/p1': () => json(200, playlist([track('t1', 0)])),
    })
    renderWithProviders(<PlaylistPage id="p1" />)
    await screen.findByText('Bài t1')
    const sensors = dndProps.current!.sensors as { sensor: unknown }[]
    expect(sensors.some((s) => s.sensor === dnd.KeyboardSensor)).toBe(true)
    expect(screen.getByRole('button', { name: /Kéo để sắp xếp/ })).toBeInTheDocument()
  })

  it('PlaylistPage_Guest_RedirectsToLoginWithoutLibraryRequest', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<PlaylistPage id="p1" />)
    await waitFor(() => expect(window.location.pathname).toBe('/login'))
    expect(calls.map((c) => c.key)).toEqual(['GET /api/auth/me'])
  })
})

describe('LibraryPage', () => {
  it('CreatePlaylist_At200Limit_ShowsMessage', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/auth/csrf': () => json(200, { token: 'x' }),
      'GET /api/me/playlists': () => json(200, []),
      'POST /api/me/playlists': () => json(409, { message: 'Đã đạt giới hạn.' }),
    })
    renderWithProviders(<LibraryPage />)
    await screen.findByText('Bạn chưa có playlist nào.')
    await userEvent.type(screen.getByLabelText('Tên playlist'), 'Mới')
    await userEvent.click(screen.getByRole('button', { name: 'Tạo playlist' }))
    expect(await screen.findByText(LIMIT)).toBeInTheDocument()
  })

  it('CreatePlaylist_BlankName_ShowsValidationWithoutRequest', async () => {
    const { calls } = mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/me/playlists': () => json(200, []),
    })
    renderWithProviders(<LibraryPage />)
    await screen.findByText('Bạn chưa có playlist nào.')
    await userEvent.type(screen.getByLabelText('Tên playlist'), '   ')
    fireEvent.submit(screen.getByLabelText('Tên playlist').closest('form')!)
    expect(await screen.findByText('Tên playlist phải dài 1 đến 100 ký tự.')).toBeInTheDocument()
    expect(calls.some((c) => c.key.startsWith('POST'))).toBe(false)
  })

  it('CreatePlaylist_InputAndSubmit_ShareOneContainer', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/me/playlists': () => json(200, []),
    })
    renderWithProviders(<LibraryPage />)
    await screen.findByText('Bạn chưa có playlist nào.')
    const row = screen.getByLabelText('Tên playlist').closest('.lib-create__row')
    expect(row).not.toBeNull()
    expect(within(row as HTMLElement).getByRole('button', { name: 'Tạo playlist' })).toBeInTheDocument()
  })

  it('LibraryPage_Guest_RedirectsToLoginWithoutLibraryRequest', async () => {
    const { calls } = mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<LibraryPage />)
    await waitFor(() => expect(window.location.pathname).toBe('/login'))
    expect(calls.map((c) => c.key)).toEqual(['GET /api/auth/me'])
  })
})
