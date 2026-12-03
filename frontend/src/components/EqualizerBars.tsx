import { usePlayer } from '../player/PlayerContext'

/** Animated three-bar equaliser shown in place of the track number while that track is current. */
export function EqualizerBars({ playing }: { playing: boolean }) {
  return (
    <span className={`eq${playing ? '' : ' eq--paused'}`} aria-hidden="true">
      <span />
      <span />
      <span />
    </span>
  )
}

/** The track-number cell: the equaliser (with a screen-reader label) when this track is the current one. */
export function TrackNumber({ trackId, index }: { trackId: string; index: number }) {
  const { current, isPlaying } = usePlayer()
  const active = current?.id === trackId
  return (
    <span className="track__n">
      {active ? <><EqualizerBars playing={isPlaying} /><span className="sr-only">Đang phát</span></> : index + 1}
    </span>
  )
}
