const KEY = 'mw.recentSearches'
const MAX = 10

export function readRecent(): string[] {
  try {
    const v: unknown = JSON.parse(localStorage.getItem(KEY) ?? '[]')
    return Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string').slice(0, MAX) : []
  } catch {
    return []
  }
}

export function addRecent(q: string): string[] {
  const term = q.trim()
  if (!term) return readRecent()
  const next = [term, ...readRecent().filter((x) => x !== term)].slice(0, MAX)
  try { localStorage.setItem(KEY, JSON.stringify(next)) } catch { /* storage unavailable */ }
  return next
}

export function clearRecent(): void {
  try { localStorage.removeItem(KEY) } catch { /* storage unavailable */ }
}
