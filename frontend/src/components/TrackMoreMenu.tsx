import { useState } from 'react'
import { usePlayer, type PlayableTrack } from '../player/PlayerContext'

const FULL_COPY = 'Hàng đợi đã đầy.'

export type ExtraMenuItem = { label: string; onSelect: () => void }

/**
 * "More" menu for a track row. "Thêm vào hàng đợi" is offered for available tracks; `extraItems` are
 * appended (for example "Bỏ thích" on the liked-songs page). Unavailable tracks keep the menu open only
 * when there is an extra item to act on.
 */
export function TrackMoreMenu({ track, extraItems = [] }: { track: PlayableTrack; extraItems?: ExtraMenuItem[] }) {
  const { enqueue } = usePlayer()
  const [open, setOpen] = useState(false)
  const [full, setFull] = useState(false)
  const add = () => {
    if (enqueue(track)) { setOpen(false); setFull(false) } else setFull(true)
  }
  return (
    <span className="menu">
      <button className="icon-btn icon-btn--sm" aria-label={`Tùy chọn cho ${track.title}`} aria-haspopup="menu" aria-expanded={open}
        disabled={!track.isAvailable && extraItems.length === 0} onClick={() => { setFull(false); setOpen((v) => !v) }}>
        <span aria-hidden="true">⋯</span>
      </button>
      {open && (
        <div className="menu__list" role="menu" aria-label="Tùy chọn bài hát">
          {track.isAvailable && <button role="menuitem" className="menu__item" onClick={add}>Thêm vào hàng đợi</button>}
          {extraItems.map((item) => (
            <button key={item.label} role="menuitem" className="menu__item"
              onClick={() => { setOpen(false); item.onSelect() }}>{item.label}</button>
          ))}
          {full && <p className="msg msg--error" role="alert">{FULL_COPY}</p>}
        </div>
      )}
    </span>
  )
}
