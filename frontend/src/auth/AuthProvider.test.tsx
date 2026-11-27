import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider, useAuth } from './AuthProvider'
import { resetCsrfToken } from './api'
import { json, mockFetch } from '../test/mockFetch'

function Probe() {
  const { status, user, login, logout } = useAuth()
  return (
    <div>
      <span data-testid="status">{status}</span>
      <span data-testid="user">{user?.email ?? 'none'}</span>
      <button onClick={() => void login('a@b.co', 'secret123')}>do-login</button>
      <button onClick={() => void logout()}>do-logout</button>
    </div>
  )
}

const me = { id: '1', email: 'a@b.co', displayName: 'A', role: 'User', authProvider: 'Password' }

describe('AuthProvider', () => {
  beforeEach(() => {
    resetCsrfToken()
    vi.unstubAllGlobals()
  })

  it('AuthProvider_GuestWhenMeReturns401', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(401) })
    render(<AuthProvider><Probe /></AuthProvider>)
    expect(screen.getByTestId('status')).toHaveTextContent('loading')
    await waitFor(() => expect(screen.getByTestId('status')).toHaveTextContent('guest'))
    expect(screen.getByTestId('user')).toHaveTextContent('none')
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('AuthProvider_SignedInWhenMeReturnsUser', async () => {
    mockFetch({ 'GET /api/auth/me': () => json(200, me) })
    render(<AuthProvider><Probe /></AuthProvider>)
    await waitFor(() => expect(screen.getByTestId('status')).toHaveTextContent('signedIn'))
    expect(screen.getByTestId('user')).toHaveTextContent('a@b.co')
  })

  it('AuthProvider_LoginSendsCsrfHeaderAndRefetchesToken', async () => {
    let me401 = true
    let csrfN = 0
    const { calls } = mockFetch({
      'GET /api/auth/me': () => (me401 ? json(401) : json(200, me)),
      'GET /api/auth/csrf': () => json(200, { token: `t${++csrfN}` }),
      'POST /api/auth/login': () => { me401 = false; return json(204) },
      'POST /api/auth/logout': () => json(204),
    })
    render(<AuthProvider><Probe /></AuthProvider>)
    await waitFor(() => expect(screen.getByTestId('status')).toHaveTextContent('guest'))
    await userEvent.click(screen.getByText('do-login'))
    await waitFor(() => expect(screen.getByTestId('status')).toHaveTextContent('signedIn'))
    const login = calls.find((c) => c.key === 'POST /api/auth/login')!
    expect((login.init!.headers as Record<string, string>)['X-XSRF-TOKEN']).toBe('t1')
    expect(login.init!.credentials).toBe('include')
    // token refetched after login
    await userEvent.click(screen.getByText('do-logout'))
    await waitFor(() => expect(screen.getByTestId('status')).toHaveTextContent('guest'))
    const logout = calls.find((c) => c.key === 'POST /api/auth/logout')!
    expect((logout.init!.headers as Record<string, string>)['X-XSRF-TOKEN']).toBe('t2')
  })

  it('AuthProvider_LogoutWith401IsAlreadyLoggedOut', async () => {
    mockFetch({
      'GET /api/auth/me': () => json(200, me),
      'GET /api/auth/csrf': () => json(200, { token: 't' }),
      'POST /api/auth/logout': () => json(401),
    })
    render(<AuthProvider><Probe /></AuthProvider>)
    await waitFor(() => expect(screen.getByTestId('status')).toHaveTextContent('signedIn'))
    await userEvent.click(screen.getByText('do-logout'))
    await waitFor(() => expect(screen.getByTestId('status')).toHaveTextContent('guest'))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })
})
