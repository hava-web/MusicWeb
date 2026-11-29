const KEY = 'mw.recentlyPlayed'
const MAX = 8

export type RecentItem = {
  id: string; kind: 'album' | 'artist' | 'track' | 'playlist'; title: string; subtitle: string; imageUrl: string | null
}

const KINDS = ['album', 'artist', 'track', 'playlist']

function valid(x: unknown): x is RecentItem {
  const r = x as Partial<RecentItem> | null
  return !!r && typeof r.id === 'string' && typeof r.title === 'string' && typeof r.kind === 'string' && KINDS.includes(r.kind)
}

export function readRecentlyPlayed(): RecentItem[] {
  try {
    const v: unknown = JSON.parse(localStorage.getItem(KEY) ?? '[]')
    return Array.isArray(v)
      ? v.filter(valid).map((r) => ({ ...r, subtitle: r.subtitle ?? '', imageUrl: r.imageUrl ?? null })).slice(0, MAX)
      : []
  } catch {
    return []
  }
}

export function addRecentlyPlayed(item: RecentItem): RecentItem[] {
  const next = [item, ...readRecentlyPlayed().filter((x) => !(x.id === item.id && x.kind === item.kind))].slice(0, MAX)
  try { localStorage.setItem(KEY, JSON.stringify(next)) } catch { /* storage unavailable */ }
  return next
}
