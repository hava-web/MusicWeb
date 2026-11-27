import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '../auth/AuthProvider'
import { resetCsrfToken } from '../auth/api'
import { RegisterPage } from './RegisterPage'
import { ForgotPasswordPage } from './ForgotPasswordPage'
import { ResetPasswordPage } from './ResetPasswordPage'
import { LoginPage } from './LoginPage'
import { json, mockFetch } from '../test/mockFetch'

const base = {
  'GET /api/auth/me': () => json(401),
  'GET /api/auth/csrf': () => json(200, { token: 't' }),
}

async function fillRegister() {
  await userEvent.type(screen.getByLabelText('Email'), 'a@b.co')
  await userEvent.type(screen.getByLabelText('Mật khẩu'), 'password123')
  await userEvent.type(screen.getByLabelText('Tên hiển thị'), 'T')
  await userEvent.click(screen.getByRole('button', { name: 'Đăng ký' }))
}

describe('fixed error copy', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
  })

  it('Register_500NeverShowsServerBody', async () => {
    mockFetch({ ...base, 'POST /api/auth/register': () => json(500, { message: 'stack trace' }) })
    render(<AuthProvider><RegisterPage /></AuthProvider>)
    await fillRegister()
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Có lỗi xảy ra. Thử lại sau.')
    expect(document.body.textContent).not.toContain('stack trace')
  })

  it('Register_429ShowsRateLimitCopy', async () => {
    mockFetch({ ...base, 'POST /api/auth/register': () => json(429, { message: 'raw' }) })
    render(<AuthProvider><RegisterPage /></AuthProvider>)
    await fillRegister()
    expect(await screen.findByRole('alert')).toHaveTextContent('Quá nhiều lần thử. Vui lòng đợi rồi thử lại.')
  })

  it('Login_429ShowsRateLimitCopy', async () => {
    mockFetch({ ...base, 'POST /api/auth/login': () => json(429, { message: 'raw' }) })
    render(<AuthProvider><LoginPage /></AuthProvider>)
    await userEvent.type(screen.getByLabelText('Email'), 'a@b.co')
    await userEvent.type(screen.getByLabelText('Mật khẩu'), 'password123')
    await userEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Quá nhiều lần thử. Vui lòng đợi rồi thử lại.')
  })

  it('Reset_400ShowsFixedInvalidCopy', async () => {
    window.history.replaceState(null, '', '/reset-password?token=x')
    mockFetch({ ...base, 'POST /api/auth/reset-password': () => json(400, { message: 'secret detail' }) })
    render(<AuthProvider><ResetPasswordPage /></AuthProvider>)
    await userEvent.type(screen.getByLabelText('Mật khẩu mới'), 'password123')
    await userEvent.click(screen.getByRole('button', { name: 'Đặt lại mật khẩu' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Thông tin chưa hợp lệ. Vui lòng kiểm tra lại.')
    expect(document.body.textContent).not.toContain('secret detail')
  })

  it('Register_RejectedFetchClearsBusyAndShowsGeneric', async () => {
    mockFetch({ ...base, 'POST /api/auth/register': () => { throw new TypeError('offline') } })
    render(<AuthProvider><RegisterPage /></AuthProvider>)
    await fillRegister()
    expect(await screen.findByRole('alert')).toHaveTextContent('Có lỗi xảy ra. Thử lại sau.')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Đăng ký' })).toBeEnabled())
  })

  it('Forgot_RejectedFetchClearsBusyAndShowsGeneric', async () => {
    mockFetch({ ...base, 'POST /api/auth/forgot-password': () => { throw new TypeError('offline') } })
    render(<AuthProvider><ForgotPasswordPage /></AuthProvider>)
    await userEvent.type(screen.getByLabelText('Email'), 'a@b.co')
    await userEvent.click(screen.getByRole('button', { name: 'Gửi liên kết đặt lại' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Có lỗi xảy ra. Thử lại sau.')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Gửi liên kết đặt lại' })).toBeEnabled())
  })

  it('Login_RejectedFetchClearsBusyAndShowsGeneric', async () => {
    mockFetch({ ...base, 'POST /api/auth/login': () => { throw new TypeError('offline') } })
    render(<AuthProvider><LoginPage /></AuthProvider>)
    await userEvent.type(screen.getByLabelText('Email'), 'a@b.co')
    await userEvent.type(screen.getByLabelText('Mật khẩu'), 'password123')
    await userEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Có lỗi xảy ra. Thử lại sau.')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Đăng nhập' })).toBeEnabled())
  })
})
