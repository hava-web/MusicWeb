import { formatDuration } from '../components/format'
import { usePlayer } from './PlayerContext'

const Icon = ({ d }: { d: string }) => (
  <svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true" focusable="false"><path d={d} fill="currentColor" /></svg>
)
const ICONS = {
  previous: 'M6 6h2v12H6zm3.5 6 8.5 6V6z',
  next: 'M16 6h2v12h-2zM6 18l8.5-6L6 6z',
  play: 'M8 5v14l11-7z',
  pause: 'M6 5h4v14H6zm8 0h4v14h-4z',
  queue: 'M3 6h12v2H3zm0 5h12v2H3zm0 5h8v2H3zm14-5v6.2a3 3 0 1 0 2 2.8V8h3V6h-5z',
}

const seconds = (s: number | null) => formatDuration(s === null ? null : s * 1000)

export function PlayerBar() {
  const p = usePlayer()
  const max = p.duration ?? 0
  const has = p.current !== null
  return (
    <section className="player" aria-label="Trình phát">
      <div className="player__now">
        {p.current ? (
          <>
            <span className="player__title">{p.current.title}</span>
            <span className="player__artist">{p.current.artistName}</span>
          </>
        ) : (
          <span className="player__artist">Chưa phát bài nào</span>
        )}
      </div>

      <div className="player__center">
        <div className="player__controls">
          <button className="icon-btn" aria-label="Bài trước" onClick={p.previous} disabled={!has}>
            <Icon d={ICONS.previous} />
          </button>
          <button
            className="icon-btn icon-btn--primary"
            aria-label={p.isPlaying ? 'Tạm dừng' : 'Phát'}
            onClick={p.isPlaying ? p.pause : p.play}
            disabled={!has && p.queue.length === 0}
          >
            <Icon d={p.isPlaying ? ICONS.pause : ICONS.play} />
          </button>
          <button className="icon-btn" aria-label="Bài tiếp theo" onClick={p.next} disabled={p.queue.length === 0}>
            <Icon d={ICONS.next} />
          </button>
        </div>
        <div className="player__progress">
          <span className="duration">{seconds(p.position)}</span>
          <input
            type="range"
            className="range"
            aria-label="Tiến trình"
            min={0}
            max={max}
            step="any"
            value={Math.min(p.position, max)}
            onChange={(e) => p.seek(Number(e.target.value))}
            disabled={!has || max === 0}
          />
          <span className="duration">{seconds(p.duration)}</span>
        </div>
      </div>

      <div className="player__side">
        <button className="icon-btn" aria-label="Hàng đợi" aria-pressed={p.queueOpen} onClick={p.toggleQueue}>
          <Icon d={ICONS.queue} />
        </button>
        <input
          type="range"
          className="range player__volume"
          aria-label="Âm lượng"
          min={0}
          max={1}
          step={0.01}
          value={p.volume}
          onChange={(e) => p.setVolume(Number(e.target.value))}
        />
      </div>
    </section>
  )
}
