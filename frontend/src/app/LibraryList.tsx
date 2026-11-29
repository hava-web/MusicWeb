import { useMemo } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchFollows, fetchPlaylists, fetchSavedAlbums } from '../api/library'
import { useAuth } from '../auth/AuthProvider'
import { Cover } from '../components/Cover'
import { Link } from './router'

export type LibraryFilter = 'Danh sách phát' | 'Nghệ sĩ' | 'Album'

type Row = { key: string; kind: LibraryFilter; href: string; title: string; subtitle: string; imageUrl: string | null; round: boolean }

/** The sidebar library: playlists, followed artists and saved albums. Guests get a prompt and no request. */
export function LibraryList({ filter }: { filter: LibraryFilter | null }) {
  const { user, status, openLoginModal } = useAuth()
  const signedIn = status === 'signedIn'
  const playlists = useQuery({ queryKey: ['playlists'], queryFn: fetchPlaylists, enabled: signedIn })
  const follows = useQuery({ queryKey: ['follows'], queryFn: fetchFollows, enabled: signedIn })
  const albums = useQuery({ queryKey: ['saved-albums'], queryFn: fetchSavedAlbums, enabled: signedIn })

  const rows = useMemo<Row[]>(() => [
    ...(playlists.data ?? []).map((p): Row => ({
      key: `p-${p.id}`, kind: 'Danh sách phát', href: `/playlists/${encodeURIComponent(p.id)}`, title: p.name,
      subtitle: `Danh sách phát · ${user?.displayName ?? `${p.trackCount} bài`}`, imageUrl: null, round: false,
    })),
    ...(follows.data ?? []).map((a): Row => ({
      key: `a-${a.id}`, kind: 'Nghệ sĩ', href: `/artists/${encodeURIComponent(a.id)}`, title: a.name,
      subtitle: 'Nghệ sĩ', imageUrl: a.imageUrl ?? null, round: true,
    })),
    ...(albums.data ?? []).map((a): Row => ({
      key: `b-${a.id}`, kind: 'Album', href: `/albums/${encodeURIComponent(a.id)}`, title: a.title,
      subtitle: `Album · ${a.artistName}`, imageUrl: a.coverUrl ?? null, round: false,
    })),
  ], [playlists.data, follows.data, albums.data, user])

  if (status === 'loading') return null
  if (!signedIn) {
    return (
      <p className="card__sub shell__library-empty">
        <button className="btn btn--ghost btn--sm" onClick={openLoginModal}>Đăng nhập</button> để xem thư viện của bạn.
      </p>
    )
  }
  const shown = filter ? rows.filter((r) => r.kind === filter) : rows
  const pending = playlists.isPending || follows.isPending || albums.isPending
  const failed = playlists.isError || follows.isError || albums.isError
  return (
    <>
      {pending && shown.length === 0 && <p className="card__sub">Đang tải…</p>}
      {failed && <p className="card__sub" role="alert">Không tải được thư viện. Thử lại sau.</p>}
      {!pending && !failed && shown.length === 0 && <p className="card__sub">Chưa có gì trong thư viện.</p>}
      <ul className="plain shell__library-list" aria-label="Danh sách thư viện">
        {shown.map((r) => (
          <li key={r.key}>
            <Link href={r.href} className="lib-row">
              <Cover title={r.title} round={r.round} size="sm" src={r.imageUrl} />
              <span className="lib-row__text">
                <span className="lib-row__title">{r.title}</span>
                <span className="lib-row__sub">{r.subtitle}</span>
              </span>
            </Link>
          </li>
        ))}
      </ul>
    </>
  )
}
