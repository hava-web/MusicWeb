import { AuthProvider } from './auth/AuthProvider'
import { AppShell } from './app/AppShell'
import { LoginModal } from './app/LoginModal'
import { usePathname } from './app/router'
import { LoginPage } from './pages/LoginPage'
import { RegisterPage } from './pages/RegisterPage'
import { VerifyEmailPage } from './pages/VerifyEmailPage'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage'
import { ResetPasswordPage } from './pages/ResetPasswordPage'

function Routes() {
  switch (usePathname()) {
    case '/login': return <LoginPage />
    case '/register': return <RegisterPage />
    case '/verify-email': return <VerifyEmailPage />
    case '/forgot-password': return <ForgotPasswordPage />
    case '/reset-password': return <ResetPasswordPage />
    default:
      return (
        <section>
          <h1>Chào mừng đến MusicWeb</h1>
          <p>Khám phá âm nhạc sẽ có mặt ở đây.</p>
        </section>
      )
  }
}

export default function App() {
  return (
    <AuthProvider>
      <AppShell>
        <Routes />
      </AppShell>
      <LoginModal />
    </AuthProvider>
  )
}
