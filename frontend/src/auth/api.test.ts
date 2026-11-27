import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiFetch, resetCsrfToken, setUnauthorizedHandler } from './api'
import { json, mockFetch } from '../test/mockFetch'

describe('apiFetch', () => {
  beforeEach(() => {
    resetCsrfToken()
    setUnauthorizedHandler(null)
    vi.unstubAllGlobals()
  })

  it('Get_DoesNotSendCsrfHeader', async () => {
    const { calls } = mockFetch({ 'GET /api/home': () => json(200, {}) })
    await apiFetch('/api/home')
    expect(calls).toHaveLength(1)
    expect(calls[0].init!.credentials).toBe('include')
    expect(JSON.stringify(calls[0].init!.headers ?? {})).not.toContain('XSRF')
  })

  it('Write_RetriesOnceWithFreshTokenOn400', async () => {
    let csrfN = 0
    let posts = 0
    const { calls } = mockFetch({
      'GET /api/auth/csrf': () => json(200, { token: `t${++csrfN}` }),
      'POST /api/me/x': () => (++posts === 1 ? json(400) : json(204)),
    })
    const res = await apiFetch('/api/me/x', { method: 'POST', body: '{}' })
    expect(res.status).toBe(204)
    const sent = calls.filter((c) => c.key === 'POST /api/me/x').map((c) => (c.init!.headers as Record<string, string>)['X-XSRF-TOKEN'])
    expect(sent).toEqual(['t1', 't2'])
  })

  it('SessionBound401_CallsHandler_ButLoginDoesNot', async () => {
    const handler = vi.fn()
    setUnauthorizedHandler(handler)
    mockFetch({
      'GET /api/me/library': () => json(401),
      'GET /api/auth/csrf': () => json(200, { token: 't' }),
      'POST /api/auth/login': () => json(401),
    })
    await apiFetch('/api/me/library')
    expect(handler).toHaveBeenCalledTimes(1)
    await apiFetch('/api/auth/login', { method: 'POST', body: '{}' })
    expect(handler).toHaveBeenCalledTimes(1)
  })
})

describe('apiFetch FormData', () => {
  it('Write_FormDataIsSentWithoutJsonContentTypeButWithCsrf', async () => {
    resetCsrfToken(); vi.unstubAllGlobals()
    const { calls } = mockFetch({
      'GET /api/auth/csrf': () => json(200, { token: 'f' }),
      'POST /api/up': () => json(201, {}),
    })
    const fd = new FormData(); fd.append('a', 'b')
    await apiFetch('/api/up', { method: 'POST', body: fd })
    const h = calls.find((c) => c.key === 'POST /api/up')!.init!.headers as Record<string, string>
    expect(h['Content-Type']).toBeUndefined()
    expect(h['X-XSRF-TOKEN']).toBe('f')
  })
})
