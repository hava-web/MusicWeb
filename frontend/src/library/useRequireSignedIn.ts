import { useEffect } from 'react'
import { navigate } from '../app/router'
import { useAuth } from '../auth/AuthProvider'

/** Guests are sent to /login; callers must not enable any request until this returns true. */
export function useRequireSignedIn(): { signedIn: boolean; loading: boolean } {
  const { status } = useAuth()
  useEffect(() => {
    if (status === 'guest') navigate('/login')
  }, [status])
  return { signedIn: status === 'signedIn', loading: status === 'loading' }
}
