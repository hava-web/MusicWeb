import { Cover } from '../components/Cover'
import { formatDuration } from '../components/format'
import { usePlayer } from './PlayerContext'

export function NowPlayingPanel() {
  const { current, queue, clearQueue, removeFromQueue, toggleQueue } = usePlayer()
  return (
    <section className="now" aria-label="Đang phát">
      <div className="row">
        <h2 className="now__heading">Đang phát</h2>
        <button className="btn btn--ghost btn--sm" onClick={toggleQueue}>Đóng</button>
      </div>
      {current ? (
        <div className="now__current">
          <Cover title={current.title} />
          <span className="card__title">{current.title}</span>
          <span className="card__sub">{current.artistName}</span>
        </div>
      ) : (
        <p className="card__sub">Chưa phát bài nào.</p>
      )}

      <div className="row now__section">
        <h2 className="now__heading">Tiếp theo</h2>
        <button className="btn btn--ghost btn--sm" onClick={clearQueue} disabled={queue.length === 0}>Xóa hàng đợi</button>
      </div>
      {queue.length === 0 ? (
        <p className="card__sub">Hàng đợi trống.</p>
      ) : (
        <ol className="plain now__list">
          {queue.map((t, i) => (
            <li key={`${i}-${t.id}`} className="track now__item">
              <span className="track__n">{i + 1}</span>
              <span className="track__play">
                <span className="track__title">{t.title}</span>
                <span className="track__artist">{t.artistName}</span>
              </span>
              <span className="now__end">
                <span className="duration">{formatDuration(t.durationMs)}</span>
                <button className="icon-btn icon-btn--sm" aria-label={`Xóa ${t.title} khỏi hàng đợi`} onClick={() => removeFromQueue(i)}>
                  <svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true" focusable="false">
                    <path d="M18.3 5.7 12 12l6.3 6.3-1.4 1.4L10.6 13.4 4.3 19.7 2.9 18.3 9.2 12 2.9 5.7l1.4-1.4 6.3 6.3 6.3-6.3z" fill="currentColor" />
                  </svg>
                </button>
              </span>
            </li>
          ))}
        </ol>
      )}
    </section>
  )
}
