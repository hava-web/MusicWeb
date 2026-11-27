import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { fetchMe, postLogin, postLogout, setUnauthorizedHandler, type Result, type User } from './api'

export type AuthStatus = 'loading' | 'guest' | 'signedIn'

export type AuthContextValue = {
  user: User | null
  status: AuthStatus
  login: (email: string, password: string) => Promise<Result>
  logout: () => Promise<void>
  refresh: () => Promise<void>
  loginModalOpen: boolean
  openLoginModal: () => void
  closeLoginModal: () => void
}

const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null>(null)
  const [status, setStatus] = useState<AuthStatus>('loading')
  const [loginModalOpen, setModal] = useState(false)

  const refresh = useCallback(async () => {
    try {
      const me = await fetchMe()
      setUser(me)
      setStatus(me ? 'signedIn' : 'guest')
    } catch {
      setUser(null)
      setStatus('guest')
    }
  }, [])

  useEffect(() => {
    void refresh()
  }, [refresh])

  // A 401 on any session-bound request means "not signed in": become guest and ask to sign in.
  useEffect(() => {
    setUnauthorizedHandler(() => {
      setUser(null)
      setStatus('guest')
      setModal(true)
    })
    return () => setUnauthorizedHandler(null)
  }, [])

  const login = useCallback(
    async (email: string, password: string) => {
      const result = await postLogin(email, password)
      if (result.ok) {
        await refresh()
        setModal(false)
      }
      return result
    },
    [refresh],
  )

  const logout = useCallback(async () => {
    await postLogout()
    setUser(null)
    setStatus('guest')
  }, [])

  const value = useMemo<AuthContextValue>(
    () => ({
      user, status, login, logout, refresh, loginModalOpen,
      openLoginModal: () => setModal(true),
      closeLoginModal: () => setModal(false),
    }),
    [user, status, login, logout, refresh, loginModalOpen],
  )
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used inside AuthProvider')
  return ctx
}
