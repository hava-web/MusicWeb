import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { renderWithProviders } from '../test/renderWithProviders'
import { PlayerProvider } from '../player/PlayerProvider'
import { PlayerContext, type PlayableTrack, type PlayerApi } from '../player/PlayerContext'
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

const other = { ...track, id: 't2', title: 'Other' } satisfies PlayableTrack

function renderNowPlaying(current: PlayableTrack | null, isPlaying: boolean) {
  const value = { current, isPlaying } as PlayerApi
  return render(
    <PlayerContext.Provider value={value}>
      <ol><TrackRow index={0} track={track} onPlay={() => {}} /></ol>
    </PlayerContext.Provider>,
  )
}

describe('TrackRow now-playing state', () => {
  it('shows the equaliser and green title for the current track while playing', () => {
    const { container } = renderNowPlaying(track, true)
    expect(container.querySelector('li')).toHaveClass('track--active')
    expect(container.querySelector('.eq')).not.toHaveClass('eq--paused')
    expect(screen.getByText('Đang phát')).toBeInTheDocument()
  })

  it('pauses the equaliser when the current track is paused', () => {
    const { container } = renderNowPlaying(track, false)
    expect(container.querySelector('.eq')).toHaveClass('eq--paused')
  })

  it('shows the track number for other tracks', () => {
    const { container } = renderNowPlaying(other, true)
    expect(container.querySelector('li')).not.toHaveClass('track--active')
    expect(container.querySelector('.eq')).toBeNull()
    expect(container.querySelector('.track__n')).toHaveTextContent('1')
  })
})
