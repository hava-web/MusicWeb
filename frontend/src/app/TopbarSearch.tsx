import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchSearch, toPlayable } from '../api/catalog'
import { Cover } from '../components/Cover'
import { Icon } from '../components/Icon'
import { usePlayer } from '../player/PlayerContext'
import { navigate } from './router'

export const SUGGEST_DEBOUNCE_MS = 250
/** Suggestions shown per group (tracks, albums, artists). */
const PER_GROUP = 4

type Suggestion = {
  key: string
  label: string
  sub: string
  imageUrl: string | null
  round: boolean
  onSelect: () => void
}

/** Topbar search: submits to /search on Enter, and shows live suggestions while typing. */
export function TopbarSearch() {
  const player = usePlayer()
  const [query, setQuery] = useState('')
  const [debounced, setDebounced] = useState('')
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(-1)
  const listId = useId()
  const formRef = useRef<HTMLFormElement>(null)
  const typed = query.trim()

  useEffect(() => {
    const id = window.setTimeout(() => setDebounced(typed), SUGGEST_DEBOUNCE_MS)
    return () => window.clearTimeout(id)
  }, [typed])

  const suggest = useQuery({
    queryKey: ['search', debounced],
    queryFn: () => fetchSearch(debounced),
    enabled: debounced !== '',
  })
  // Only show results that belong to what is currently typed (the debounced query may lag behind).
  const current = typed !== '' && debounced === typed ? suggest.data : undefined

  const close = () => { setOpen(false); setActive(-1) }
  const go = (href: string) => { close(); navigate(href) }

  const items: Suggestion[] = []
  if (current) {
    for (const t of current.tracks.slice(0, PER_GROUP)) {
      items.push({ key: `t-${t.id}`, label: t.title, sub: `Bài hát · ${t.artistName}`, imageUrl: t.coverUrl ?? null, round: false,
        onSelect: () => { player.playTrack(toPlayable(t)); close() } })
    }
    for (const a of current.albums.slice(0, PER_GROUP)) {
      items.push({ key: `a-${a.id}`, label: a.title, sub: `Album · ${a.artistName}`, imageUrl: a.coverUrl ?? null, round: false,
        onSelect: () => go(`/albums/${a.id}`) })
    }
    for (const a of current.artists.slice(0, PER_GROUP)) {
      items.push({ key: `r-${a.id}`, label: a.name, sub: 'Nghệ sĩ', imageUrl: a.imageUrl ?? null, round: true,
        onSelect: () => go(`/artists/${a.id}`) })
    }
  }

  const showList = open && typed !== ''
  const noResults = current !== undefined && items.length === 0

  const submit = (e: FormEvent) => {
    e.preventDefault()
    close()
    navigate(typed ? `/search?q=${encodeURIComponent(typed)}` : '/search')
  }

  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Escape') { close(); return }
    if (items.length === 0) return
    if (e.key === 'ArrowDown') {
      e.preventDefault()
      setActive((i) => (i + 1) % items.length)
    } else if (e.key === 'ArrowUp') {
      e.preventDefault()
      setActive((i) => (i <= 0 ? items.length - 1 : i - 1))
    } else if (e.key === 'Enter' && active >= 0) {
      e.preventDefault()
      items[active].onSelect()
    }
  }

  return (
    <form ref={formRef} role="search" className="topbar__search" onSubmit={submit}>
      <Icon name="search" />
      <input
        type="search"
        aria-label="Tìm kiếm"
        placeholder="Bạn muốn nghe gì?"
        value={query}
        aria-controls={showList ? listId : undefined}
        aria-activedescendant={active >= 0 ? `${listId}-${active}` : undefined}
        onChange={(e) => { setQuery(e.target.value); setOpen(true); setActive(-1) }}
        onFocus={() => setOpen(true)}
        onBlur={(e) => { if (!formRef.current?.contains(e.relatedTarget as Node | null)) close() }}
        onKeyDown={onKeyDown}
      />
      {showList && (
        <div id={listId} className="suggest" role="listbox" aria-label="Gợi ý tìm kiếm">
          <div className="suggest__hint">
            <span>↑↓ Điều hướng</span>
            <span>Enter Tìm kiếm</span>
          </div>
          {noResults && <p className="suggest__empty">Không tìm thấy kết quả.</p>}
          {items.map((it, i) => (
            <button
              key={it.key}
              id={`${listId}-${i}`}
              type="button"
              role="option"
              aria-selected={i === active}
              className={`suggest__item${i === active ? ' suggest__item--active' : ''}`}
              onMouseEnter={() => setActive(i)}
              onClick={it.onSelect}
            >
              <Cover title={it.label} size="sm" round={it.round} src={it.imageUrl} />
              <span className="suggest__text">
                <span className="suggest__title">{it.label}</span>
                <span className="suggest__sub">{it.sub}</span>
              </span>
            </button>
          ))}
        </div>
      )}
    </form>
  )
}
