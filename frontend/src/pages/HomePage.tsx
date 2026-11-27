import { useQuery } from '@tanstack/react-query'
import { fetchHome, type ShelfItemDto } from '../api/catalog'
import { Cover } from '../components/Cover'
import { Link } from '../app/router'
import { usePlayer } from '../player/PlayerContext'

function greeting(hour = new Date().getHours()): string {
  if (hour < 12) return 'Chào buổi sáng'
  if (hour < 18) return 'Chào buổi chiều'
  return 'Chào buổi tối'
}

function Item({ item }: { item: ShelfItemDto }) {
  const player = usePlayer()
  const card = (
    <>
      <Cover title={item.title} round={item.type === 'artist'} />
      <span className="card__title">{item.title}</span>
      {item.subtitle && <span className="card__sub">{item.subtitle}</span>}
    </>
  )
  if (item.type === 'track') {
    return (
      <button
        className="card"
        onClick={() => player.playTrack({
          id: item.id, title: item.title, artistName: item.subtitle ?? '', durationMs: item.durationMs, isAvailable: true,
        })}
      >
        {card}
      </button>
    )
  }
  return <Link className="card" href={`/${item.type === 'album' ? 'albums' : 'artists'}/${item.id}`}>{card}</Link>
}

export function HomePage() {
  const { data, isPending, isError } = useQuery({ queryKey: ['home'], queryFn: fetchHome })
  return (
    <section>
      <h1>{greeting()}</h1>
      {isPending && <p>Đang tải…</p>}
      {isError && <p className="msg msg--error" role="alert">Không tải được trang chủ. Thử lại sau.</p>}
      {data?.shelves.map((s) => (
        <section key={s.id} className="shelf" aria-label={s.title}>
          <h2>{s.title}</h2>
          <div className="shelf__row">{s.items.map((i) => <Item key={`${i.type}-${i.id}`} item={i} />)}</div>
        </section>
      ))}
      {data && data.shelves.length === 0 && <p>Chưa có nội dung để hiển thị.</p>}
    </section>
  )
}
