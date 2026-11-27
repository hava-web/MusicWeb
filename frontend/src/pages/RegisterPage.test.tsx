import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '../auth/AuthProvider'
import { resetCsrfToken } from '../auth/api'
import { RegisterPage } from './RegisterPage'
import { json, mockFetch } from '../test/mockFetch'

describe('RegisterPage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
  })

  it('RegisterPage_SameMessageForExistingEmail', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(401),
      'GET /api/auth/csrf': () => json(200, { token: 't' }),
      'POST /api/auth/register': () => json(202, { message: 'server text' }),
    })
    const messages: string[] = []
    for (const email of ['new@x.co', 'existing@x.co']) {
      const { unmount } = render(<AuthProvider><RegisterPage /></AuthProvider>)
      await userEvent.type(screen.getByLabelText('Email'), email)
      await userEvent.type(screen.getByLabelText('Mật khẩu'), 'password123')
      await userEvent.type(screen.getByLabelText('Tên hiển thị'), 'Tester')
      await userEvent.click(screen.getByRole('button', { name: 'Đăng ký' }))
      messages.push((await screen.findByRole('status')).textContent ?? '')
      unmount()
    }
    expect(messages[0]).toBe(messages[1])
    expect(messages[0]).toContain('Không thể đăng ký với email này. Nếu bạn đã có tài khoản, hãy thử đăng nhập.')
  })
})
