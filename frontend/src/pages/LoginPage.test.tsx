import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '../auth/AuthProvider'
import { resetCsrfToken } from '../auth/api'
import { LoginPage } from './LoginPage'
import { json, mockFetch } from '../test/mockFetch'

const base = {
  'GET /api/auth/me': () => json(401),
  'GET /api/auth/csrf': () => json(200, { token: 't' }),
}

function setup(search = '') {
  window.history.replaceState(null, '', `/login${search}`)
  return render(<AuthProvider><LoginPage /></AuthProvider>)
}

describe('LoginPage', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
  })

  it('LoginPage_ShowsGenericErrorOnFailure', async () => {
    mockFetch({ ...base, 'POST /api/auth/login': () => json(401, { message: 'Email hoặc mật khẩu không đúng.' }) })
    setup()
    await userEvent.type(screen.getByLabelText('Email'), 'x@y.co')
    await userEvent.type(screen.getByLabelText('Mật khẩu'), 'wrongpass1')
    await userEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Email hoặc mật khẩu không đúng.')
  })

  it('LoginPage_GoogleButtonLinksToStart', async () => {
    mockFetch(base)
    setup()
    expect(screen.getByRole('link', { name: /Google/ })).toHaveAttribute('href', '/api/auth/google/start')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Đăng nhập' })).toBeEnabled())
  })

  it.each([
    ['google_unverified', 'Email Google chưa được xác minh. Hãy xác minh email trên Google rồi thử lại.'],
    ['google_failed', 'Đăng nhập Google không thành công. Thử lại sau.'],
    ['<script>x</script>', 'Đăng nhập Google không thành công. Thử lại sau.'],
  ])('LoginPage_MapsGoogleError_%s', async (code, text) => {
    mockFetch(base)
    setup(`?error=${encodeURIComponent(code)}`)
    expect(await screen.findByRole('alert')).toHaveTextContent(text)
    expect(screen.getByRole('alert').textContent).not.toContain('<script>')
  })
})
