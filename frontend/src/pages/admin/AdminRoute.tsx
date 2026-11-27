import { useEffect, type ReactNode } from 'react'
import { navigate } from '../../app/router'
import { useAuth } from '../../auth/AuthProvider'

/** Renders children only for an admin. Children (and their requests) never mount for anyone else. */
export function AdminRoute({ children }: { children: ReactNode }) {
  const { status, user } = useAuth()
  const isAdmin = status === 'signedIn' && user?.role.toLowerCase() === 'admin'
  useEffect(() => {
    if (status === 'guest') navigate('/login')
    else if (status === 'signedIn' && !isAdmin) navigate('/')
  }, [status, isAdmin])
  return isAdmin ? <>{children}</> : null
}
