import { useState } from 'react'
import { usePlayer, type PlayableTrack } from '../player/PlayerContext'

const FULL_COPY = 'Hàng đợi đã đầy.'

/** "More" menu for a track row. Its one item adds the track to the end of the queue. */
export function TrackMoreMenu({ track }: { track: PlayableTrack }) {
  const { enqueue } = usePlayer()
  const [open, setOpen] = useState(false)
  const [full, setFull] = useState(false)
  const add = () => {
    if (enqueue(track)) { setOpen(false); setFull(false) } else setFull(true)
  }
  return (
    <span className="menu">
      <button className="icon-btn icon-btn--sm" aria-label={`Tùy chọn cho ${track.title}`} aria-haspopup="menu" aria-expanded={open}
        disabled={!track.isAvailable} onClick={() => { setFull(false); setOpen((v) => !v) }}>
        <span aria-hidden="true">⋯</span>
      </button>
      {open && (
        <div className="menu__list" role="menu" aria-label="Tùy chọn bài hát">
          <button role="menuitem" className="menu__item" onClick={add}>Thêm vào hàng đợi</button>
          {full && <p className="msg msg--error" role="alert">{FULL_COPY}</p>}
        </div>
      )}
    </span>
  )
}
