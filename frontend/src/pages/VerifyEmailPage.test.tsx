import { StrictMode } from 'react'
import { render, screen } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { resetCsrfToken } from '../auth/api'
import { VerifyEmailPage } from './VerifyEmailPage'
import { json, mockFetch } from '../test/mockFetch'

describe('VerifyEmailPage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
  })

  it('VerifyEmailPage_StrictModeRemount_SendsTheSingleUseTokenOnce', async () => {
    window.history.pushState({}, '', '/verify-email?token=once-only')
    let used = false
    const { calls } = mockFetch({
      'GET /api/auth/csrf': () => json(200, { token: 't' }),
      // The server consumes the token: a second POST of the same token is rejected.
      'POST /api/auth/verify-email': () => {
        if (used) return json(400, { message: 'used' })
        used = true
        return new Response(null, { status: 204 })
      },
    })
    render(<StrictMode><VerifyEmailPage /></StrictMode>)
    expect(await screen.findByText('Email đã được xác minh. Bạn có thể đăng nhập.')).toBeInTheDocument()
    expect(calls.filter((c) => c.key === 'POST /api/auth/verify-email')).toHaveLength(1)
  })
})
