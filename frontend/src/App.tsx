import type { ComponentType } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { AuthProvider } from './auth/AuthProvider'
import { AppShell } from './app/AppShell'
import { LoginModal } from './app/LoginModal'
import { usePathname, useSearch } from './app/router'
import { LoginPage } from './pages/LoginPage'
import { RegisterPage } from './pages/RegisterPage'
import { VerifyEmailPage } from './pages/VerifyEmailPage'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage'
import { ResetPasswordPage } from './pages/ResetPasswordPage'
import { HomePage } from './pages/HomePage'
import { SearchPage } from './pages/SearchPage'
import { GenrePage } from './pages/GenrePage'
import { ArtistPage } from './pages/ArtistPage'
import { AlbumPage } from './pages/AlbumPage'
import { LibraryPage } from './pages/LibraryPage'
import { LikedSongsPage } from './pages/LikedSongsPage'
import { PlaylistPage } from './pages/PlaylistPage'
import { AdminRoute } from './pages/admin/AdminRoute'
import { AdminUploadPage } from './pages/admin/AdminUploadPage'
import { AdminLayout } from './pages/admin/AdminCommon'
import { AdminArtistsPage } from './pages/admin/AdminArtistsPage'
import { AdminAlbumsPage } from './pages/admin/AdminAlbumsPage'
import { AdminGenresPage } from './pages/admin/AdminGenresPage'
import { AdminTracksPage } from './pages/admin/AdminTracksPage'
import { AdminShelvesPage } from './pages/admin/AdminShelvesPage'
import { PlayerProvider } from './player/PlayerProvider'
import { PlayerBar } from './player/PlayerBar'
import { NowPlayingPanel } from './player/NowPlayingPanel'
import { PreviewLimitModal } from './player/PreviewLimitModal'

const ADMIN_PAGES: Record<string, ComponentType> = {
  '/admin': AdminArtistsPage,
  '/admin/artists': AdminArtistsPage,
  '/admin/albums': AdminAlbumsPage,
  '/admin/genres': AdminGenresPage,
  '/admin/tracks': AdminTracksPage,
  '/admin/shelves': AdminShelvesPage,
  '/admin/upload': AdminUploadPage,
}

const queryClient = new QueryClient({ defaultOptions: { queries: { retry: 1, staleTime: 30_000 } } })

function Routes() {
  const path = usePathname()
  const search = useSearch()
  const detail = /^\/(artists|albums)\/([^/]+)$/.exec(path)
  if (detail) return detail[1] === 'artists' ? <ArtistPage id={detail[2]} /> : <AlbumPage id={detail[2]} />
  const genre = /^\/genres\/([^/]+)$/.exec(path)
  if (genre) return <GenrePage id={genre[1]} />
  const playlist = /^\/playlists\/([^/]+)$/.exec(path)
  if (playlist) return <PlaylistPage id={playlist[1]} />
  const AdminPage = ADMIN_PAGES[path]
  if (AdminPage) return <AdminRoute key={path}><AdminLayout><AdminPage /></AdminLayout></AdminRoute>
  switch (path) {
    case '/library': return <LibraryPage />
    case '/liked': return <LikedSongsPage />
    case '/login': return <LoginPage />
    case '/register': return <RegisterPage />
    case '/verify-email': return <VerifyEmailPage />
    case '/forgot-password': return <ForgotPasswordPage />
    case '/reset-password': return <ResetPasswordPage />
    case '/search': return <SearchPage key={search} />
    default: return <HomePage />
  }
}

function Shell() {
  return (
    <AppShell player={<PlayerBar />} rightPanel={<NowPlayingPanel />}>
      <Routes />
    </AppShell>
  )
}

export default function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <PlayerProvider>
          <Shell />
          <LoginModal />
          <PreviewLimitModal />
        </PlayerProvider>
      </AuthProvider>
    </QueryClientProvider>
  )
}
