import { vi } from 'vitest'

export type Route = (init: RequestInit | undefined, url: string) => Response | Promise<Response>

export function json(status: number, body?: unknown): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
  })
}

/** Routes keyed by "METHOD /path". Unmatched requests fail the test loudly. */
export function mockFetch(routes: Record<string, Route>) {
  const calls: { key: string; init?: RequestInit }[] = []
  const fn = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    const key = `${init?.method ?? 'GET'} ${url}`
    calls.push({ key, init })
    const route = routes[key]
    if (!route) throw new Error(`Unmocked request: ${key}`)
    return route(init, url)
  })
  vi.stubGlobal('fetch', fn)
  return { fn, calls }
}
