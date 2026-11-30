import { screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { renderWithProviders } from '../test/renderWithProviders'
import { PlayerProvider } from '../player/PlayerProvider'
import type { PlayableTrack } from '../player/PlayerContext'
import { TrackRow } from './TrackRow'

const track = { id: 't1', title: 'Neon Rain', artistName: 'Nova Keys', durationMs: 40000, isAvailable: true } satisfies PlayableTrack

describe('TrackRow', () => {
  it('TrackRow_WithPlaysAndMenu_RendersAllCellsInOneRowElement', () => {
    renderWithProviders(
      <PlayerProvider>
        <ol><TrackRow index={0} track={track} onPlay={() => {}} showCover plays={1234} queueable /></ol>
      </PlayerProvider>,
    )
    const row = screen.getByText('Neon Rain').closest('li')!
    expect(row).toContainElement(screen.getByRole('button', { name: /Tùy chọn cho Neon Rain/ }))
    expect(row.querySelector('.track__plays')).toHaveTextContent('1.234')
    expect(row.querySelector('.duration')).toHaveTextContent('0:40')
    expect(row.querySelector('.track__actions')).not.toBeNull()
  })
})
