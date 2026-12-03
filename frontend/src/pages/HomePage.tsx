import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchGenres, fetchHome, genreImage, type HomeFilter, type ShelfItemDto } from '../api/catalog'
import { Cover } from '../components/Cover'
import { Link } from '../app/router'
import { readRecentlyPlayed } from './recentlyPlayed'

function greeting(hour = new Date().getHours()): string {
  if (hour < 12) return 'Chào buổi sáng'
  if (hour < 18) return 'Chào buổi chiều'
  return 'Chào buổi tối'
}

// 'mood' has no data yet: its tab shows a placeholder and makes no request.
const CHIPS: { label: string; filter: HomeFilter | 'mood' }[] = [
  { label: 'Tất cả', filter: 'all' },
  { label: 'Mới phát hành', filter: 'new' },
  { label: 'Bảng xếp hạng', filter: 'chart' },
  { label: 'Tâm trạng', filter: 'mood' },
]
// Shelves show this many items until "Hiển thị tất cả" expands them.
const SHELF_PREVIEW = 6
const TYPE_LABEL = { track: 'Bài hát', album: 'Album', artist: 'Nghệ sĩ', playlist: 'Danh sách phát' }

function Card({ href, title, subtitle, imageUrl, round }: {
  href: string | null; title: string; subtitle: string; imageUrl: string | null; round: boolean
}) {
  const body = (
    <>
      <Cover title={title} round={round} src={imageUrl} />
      <span className="card__title">{title}</span>
      {subtitle && <span className="card__sub">{subtitle}</span>}
    </>
  )
  return href ? <Link className="card" href={href}>{body}</Link> : <div className="card">{body}</div>
}

function itemHref(i: ShelfItemDto): string | null {
  if (i.type === 'track') return i.albumId ? `/albums/${i.albumId}` : null
  return `/${i.type === 'album' ? 'albums' : 'artists'}/${i.id}`
}

export function HomePage() {
  const [chip, setChip] = useState(CHIPS[0])
  const filter = chip.filter
  const isMood = filter === 'mood'
  const isAll = filter === 'all'
  const home = useQuery({
    queryKey: ['home', filter],
    queryFn: () => fetchHome(filter as HomeFilter),
    enabled: !isMood,
  })
  const genres = useQuery({ queryKey: ['genres'], queryFn: () => fetchGenres(), enabled: isAll })
  const [recent] = useState(readRecentlyPlayed)
  const [expanded, setExpanded] = useState<Set<string>>(() => new Set())

  function toggleShelf(id: string) {
    setExpanded((prev) => {
      const next = new Set(prev)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })
  }

  const loading = !isMood && (home.isPending || (isAll && genres.isPending))
  const shelves = isMood ? [] : (home.data?.shelves ?? [])
  const genreList = isAll ? (genres.data ?? []) : []
  const failed = !isMood && home.isError && (!isAll || genres.isError)

  return (
    <section className="home">
      <h1 className="home__greeting">{greeting()}</h1>
      <div className="chips" role="group" aria-label="Bộ lọc">
        {CHIPS.map((c) => (
          <button key={c.label} type="button" className="chip" aria-pressed={chip === c} onClick={() => setChip(c)}>{c.label}</button>
        ))}
      </div>

      {isAll && recent.length > 0 && (
        <section className="home__section" aria-labelledby="home-recent">
          <h2 id="home-recent">Tìm kiếm gần đây</h2>
          <div className="grid">
            {recent.map((r) => (
              <Card key={`${r.kind}-${r.id}`}
                href={r.kind === 'album' || r.kind === 'artist' ? `/${r.kind}s/${r.id}` : null}
                title={r.title} subtitle={[TYPE_LABEL[r.kind], r.subtitle].filter(Boolean).join(' · ')}
                imageUrl={r.imageUrl} round={r.kind === 'artist'} />
            ))}
          </div>
        </section>
      )}

      {loading && (
        <div className="grid" data-testid="home-skeleton" aria-busy="true" aria-label="Đang tải">
          {Array.from({ length: 6 }, (_, i) => <div key={i} className="skeleton" />)}
        </div>
      )}
      {failed && <p className="msg msg--error" role="alert">Không tải được trang chủ. Thử lại sau.</p>}

      {isMood && <p className="home__empty">Sắp có</p>}

      {shelves.map((s) => {
        const isOpen = expanded.has(s.id)
        const items = isOpen ? s.items : s.items.slice(0, SHELF_PREVIEW)
        return (
          <section key={s.id} className="home__section" aria-label={s.title}>
            <div className="section-head">
              <h2>{s.title}</h2>
              {s.items.length > SHELF_PREVIEW && (
                <button type="button" className="link-btn" aria-expanded={isOpen} onClick={() => toggleShelf(s.id)}>
                  {isOpen ? 'Thu gọn' : 'Hiển thị tất cả'}
                </button>
              )}
            </div>
            <div className="grid">
              {items.map((i) => (
                <Card key={`${i.type}-${i.id}`} href={itemHref(i)} title={i.title} subtitle={i.subtitle ?? ''}
                  imageUrl={i.imageUrl} round={i.type === 'artist'} />
              ))}
            </div>
          </section>
        )
      })}

      {genreList.length > 0 && (
        <section className="home__section" aria-labelledby="home-browse">
          <h2 id="home-browse">Duyệt tất cả</h2>
          <div className="grid">
            {genreList.map((g, idx) => {
              const img = genreImage(g)
              return (
                <Link key={g.id} className={`genre genre--${idx % 4}`} href={`/genres/${g.id}`}>
                  {img && <img className="genre__img" src={img} alt="" loading="lazy" />}
                  <span className="genre__name">{g.name}</span>
                </Link>
              )
            })}
          </div>
        </section>
      )}

      {!loading && !failed && !isMood && shelves.length === 0 && genreList.length === 0 && (
        <p className="home__empty">Chưa có nội dung để hiển thị.</p>
      )}
    </section>
  )
}
