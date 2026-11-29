import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { PlayerBar } from './PlayerBar'

describe('PlayerBar', () => {
  it('PlayerBar_Idle_ShowsAllControlsAsLabelledButtons', () => {
    render(<PlayerBar />)
    for (const n of ['Thích', 'Xáo trộn', 'Bài trước', 'Phát', 'Bài tiếp theo', 'Lặp lại', 'Hàng đợi', 'Bạn bè đang nghe'])
      expect(screen.getByRole('button', { name: n })).toBeInTheDocument()
    expect(screen.getByRole('slider', { name: 'Âm lượng' })).toBeInTheDocument()
    expect(screen.getByRole('slider', { name: 'Tiến trình' })).toBeInTheDocument()
    expect(screen.getByText('Chưa phát bài nào')).toBeInTheDocument()
  })
})
