import { screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { json, mockFetch } from '../test/mockFetch'
import { renderWithProviders } from '../test/renderWithProviders'
import { PlayerBar } from './PlayerBar'

describe('PlayerBar', () => {
  it('PlayerBar_Idle_ShowsAllControlsAsLabelledButtons', () => {
    mockFetch({ 'GET /api/auth/me': () => json(401) })
    renderWithProviders(<PlayerBar />)
    for (const n of ['Thích', 'Xáo trộn', 'Bài trước', 'Phát', 'Bài tiếp theo', 'Lặp lại: tắt', 'Hàng đợi', 'Bạn bè đang nghe'])
      expect(screen.getByRole('button', { name: n })).toBeInTheDocument()
    expect(screen.getByRole('slider', { name: 'Âm lượng' })).toBeInTheDocument()
    expect(screen.getByRole('slider', { name: 'Tiến trình' })).toBeInTheDocument()
    expect(screen.getByText('Chưa phát bài nào')).toBeInTheDocument()
  })
})
