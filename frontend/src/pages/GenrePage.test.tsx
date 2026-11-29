import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { GenrePage } from './GenrePage'

const track = (n: number) => ({
  id: `t${n}`, title: `Bài ${n}`, artistId: 'a', artistName: 'Sơn', albumId: 'al', albumTitle: 'Chúng Ta',
  coverUrl: null, durationMs: 60000, playsCount: 1,
})
const genres = [{ id: 'g1', name: 'Pop', hasImage: false, imageUrl: null }]

describe('GenrePage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
  })

  it('GenrePage_NotFound_ShowsFixedCopy', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/genres?all=true': () => json(200, genres),
      'GET /api/genres/g1/tracks?page=1&pageSize=20': () => json(404, { error: 'server text' }),
    })
    renderWithProviders(<GenrePage id="g1" />)
    expect(await screen.findByText('Không tìm thấy thể loại.')).toBeInTheDocument()
    expect(screen.queryByText(/server text/)).not.toBeInTheDocument()
  })

  it('GenrePage_OtherError_ShowsGenericMessage', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/genres?all=true': () => json(200, genres),
      'GET /api/genres/g1/tracks?page=1&pageSize=20': () => json(500, { error: 'boom' }),
    })
    renderWithProviders(<GenrePage id="g1" />)
    expect(await screen.findByText('Không tải được thể loại. Thử lại sau.')).toBeInTheDocument()
  })

  it('GenrePage_LoadMore_AppendsNextPage', async () => {
    const { calls } = mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/genres?all=true': () => json(200, genres),
      'GET /api/genres/g1/tracks?page=1&pageSize=20': () => json(200, { items: [track(1)], page: 1, pageSize: 20, total: 21 }),
      'GET /api/genres/g1/tracks?page=2&pageSize=20': () => json(200, { items: [track(2)], page: 2, pageSize: 20, total: 21 }),
    })
    renderWithProviders(<GenrePage id="g1" />)
    expect(await screen.findByRole('heading', { name: 'Pop' })).toBeInTheDocument()
    expect(await screen.findByText('Bài 1')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Tải thêm' }))
    expect(await screen.findByText('Bài 2')).toBeInTheDocument()
    expect(screen.getByText('Bài 1')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Tải thêm' })).not.toBeInTheDocument()
    expect(calls.filter((c) => c.key.includes('/tracks'))).toHaveLength(2)
  })
})
