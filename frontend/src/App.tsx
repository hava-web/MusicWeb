import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { AuthProvider } from './auth/AuthProvider'
import { AppShell } from './app/AppShell'
import { LoginModal } from './app/LoginModal'
import { usePathname } from './app/router'
import { LoginPage } from './pages/LoginPage'
import { RegisterPage } from './pages/RegisterPage'
import { VerifyEmailPage } from './pages/VerifyEmailPage'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage'
import { ResetPasswordPage } from './pages/ResetPasswordPage'
import { HomePage } from './pages/HomePage'
import { SearchPage } from './pages/SearchPage'
import { ArtistPage } from './pages/ArtistPage'
import { AlbumPage } from './pages/AlbumPage'

const queryClient = new QueryClient({ defaultOptions: { queries: { retry: 1, staleTime: 30_000 } } })

function Routes() {
  const path = usePathname()
  const detail = /^\/(artists|albums)\/([^/]+)$/.exec(path)
  if (detail) return detail[1] === 'artists' ? <ArtistPage id={detail[2]} /> : <AlbumPage id={detail[2]} />
  switch (path) {
    case '/login': return <LoginPage />
    case '/register': return <RegisterPage />
    case '/verify-email': return <VerifyEmailPage />
    case '/forgot-password': return <ForgotPasswordPage />
    case '/reset-password': return <ResetPasswordPage />
    case '/search': return <SearchPage />
    default: return <HomePage />
  }
}

export default function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <AppShell>
          <Routes />
        </AppShell>
        <LoginModal />
      </AuthProvider>
    </QueryClientProvider>
  )
}
