import { HeartButton } from '../components/HeartButton'
import { formatDuration } from '../components/format'
import { Icon } from '../components/Icon'
import { usePlayer } from './PlayerContext'

const REPEAT_LABEL = { off: 'Lặp lại: tắt', all: 'Lặp lại tất cả', one: 'Lặp lại một bài' } as const

const seconds = (s: number | null) => formatDuration(s === null ? null : s * 1000)

export function PlayerBar() {
  const p = usePlayer()
  const max = p.duration ?? 0
  const has = p.current !== null
  return (
    <section className="player" aria-label="Trình phát">
      <div className="player__left">
        <div className="player__art" aria-hidden="true">
          {p.current?.coverUrl ? <img className="cover__img" src={p.current.coverUrl} alt="" /> : p.current ? p.current.title.trim().charAt(0).toUpperCase() : <Icon name="note" />}
        </div>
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
        <HeartButton trackId={p.current?.id ?? null} />
      </div>

      <div className="player__center">
        <div className="player__controls">
          <button className={`icon-btn${p.shuffle ? ' icon-btn--on' : ''}`} aria-label="Xáo trộn" aria-pressed={p.shuffle} onClick={p.toggleShuffle}>
            <Icon name="shuffle" />
          </button>
          <button className="icon-btn" aria-label="Bài trước" onClick={p.previous} disabled={!has}>
            <Icon name="previous" />
          </button>
          <button
            className="icon-btn icon-btn--primary"
            aria-label={p.isPlaying ? 'Tạm dừng' : 'Phát'}
            onClick={p.isPlaying ? p.pause : p.play}
            disabled={!has && p.queue.length === 0}
          >
            <Icon name={p.isPlaying ? 'pause' : 'play'} />
          </button>
          <button className="icon-btn" aria-label="Bài tiếp theo" onClick={p.next} disabled={p.queue.length === 0}>
            <Icon name="next" />
          </button>
          <button className={`icon-btn${p.repeat === 'off' ? '' : ' icon-btn--on'}`} aria-label={REPEAT_LABEL[p.repeat]} aria-pressed={p.repeat !== 'off'} onClick={p.cycleRepeat}>
            <Icon name="repeat" />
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
          <Icon name="queue" />
        </button>
        <button className="icon-btn" aria-label="Bạn bè đang nghe"><Icon name="friends" /></button>
        <Icon name="volume" />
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
