# MusicWeb MVP Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a music streaming web app where guests browse and hear 30-second previews, and signed-in users get full playback, a library, and playlists, with email/password and Google sign-in and an admin page to upload tracks.

**Architecture:** A .NET 10 Web API (ASP.NET Core, EF Core, PostgreSQL) serves JSON and streams audio from the same origin. A React 18 + TypeScript SPA (Vite) talks to it through a reverse proxy in production and the Vite dev proxy locally. Auth is a server-managed cookie session. Audio files are stored on disk; FFmpeg cuts the 30-second preview at upload time.

**Tech Stack:** .NET 10, ASP.NET Core Web API, EF Core + Npgsql, ASP.NET Core Identity password hasher (Argon2id not used; the Identity `PasswordHasher<T>` is used), Google.Apis.Auth, FFmpeg (CLI), xUnit, Testcontainers (PostgreSQL), React 18, TypeScript, Vite, React Router, TanStack Query, Vitest, React Testing Library, Playwright.

**Spec:** `docs/superpowers/specs/2026-11-27-musicweb-mvp-design.md`

## Global Constraints

- Frontend framework: React 18 (not 19).
- Backend framework: .NET 10.
- Database: PostgreSQL.
- Session cookie: `httpOnly`, `Secure`, `SameSite=Lax`, sliding expiry of 14 days.
- Password: minimum 8 characters, hashed with `PasswordHasher<User>`.
- Password reset link: valid 60 minutes, single use.
- Email verification required before password sign-in.
- Google email is accepted only when `email_verified=true`.
- Login rate limit by IP and by email.
- Upload: MP3 or M4A only, maximum 50 MB per file.
- Preview length: 30 seconds, cut server-side at upload.
- Playlist limits: 500 tracks per playlist, 200 playlists per account.
- Accent colour `#1DB954`; fonts Wix Madefor Display (headings), Instrument Sans (body), Source Code Pro (durations).
- Layout must work at phone width without horizontal scroll.
- Copy for registration conflicts and login failures is generic (see spec 5.3).
- Repository is not yet a git repository. Task 1 initialises it.
- Commit messages end with: `Co-Authored-By: Claude Haiku 5.5 <noreply@anthropic.com>`

## Review Focus

1. Guest seeks or reloads during a preview: playback must still stop at 30 seconds, and the server must not return the full file. Pinned in Task 9.
2. Email login with different letter case (`User@Mail.com` vs `user@mail.com`): must match the same account. Pinned in Task 3.
3. Google sign-in with `email_verified=false`: must be rejected with a message asking the user to verify the email on Google. Pinned in Task 5.
4. Track hidden by admin while in a playlist or Liked Songs: must not crash the playlist view, and must not appear in playback. Pinned in Task 10.
5. Upload with a renamed file (e.g. `.exe` renamed to `.mp3`) or a file over 50 MB: must be rejected before FFmpeg runs. Pinned in Task 8.

---

### Task 1: Repository scaffold and local database

**Files:**
- Create: `backend/MusicWeb.Api/MusicWeb.Api.csproj`
- Create: `backend/MusicWeb.Api/Program.cs`
- Create: `backend/MusicWeb.Api.Tests/MusicWeb.Api.Tests.csproj`
- Create: `backend/MusicWeb.Api.Tests/HealthTests.cs`
- Create: `frontend/` (Vite React TS template, `package.json` pinned to React 18)
- Create: `frontend/vite.config.ts` (proxy `/api` to `http://localhost:5080`)
- Create: `docker-compose.yml` (PostgreSQL 16)
- Create: `.gitignore`
- Test: `backend/MusicWeb.Api.Tests/HealthTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `GET /api/health` returns `200` with body `{"status":"ok"}`. Used by all later tasks for smoke tests.

- [ ] **Step 1: Initialise git and create the solution folders**

Run: `git init && git add -A && git commit -m "chore: initial design docs"`
Expected: a new repository with the `docs/` folder committed.

- [ ] **Step 2: Write the failing health test**

`HealthTests.cs`: a `WebApplicationFactory<Program>` test that calls `GET /api/health` and asserts status `200` and `status == "ok"`.

- [ ] **Step 3: Run the test to verify it fails**

Run: `dotnet test backend/MusicWeb.Api.Tests`
Expected: FAIL, endpoint not found (404).

- [ ] **Step 4: Create the API project and the health endpoint**

Minimal minimal-API app; `Program.cs` must expose `public partial class Program` for the test factory. Add packages: `Microsoft.EntityFrameworkCore`, `Npgsql.EntityFrameworkCore.PostgreSQL`, `Microsoft.AspNetCore.Authentication.Google`.

- [ ] **Step 5: Run the test to verify it passes**

Run: `dotnet test backend/MusicWeb.Api.Tests`
Expected: PASS.

- [ ] **Step 6: Scaffold the frontend and verify the build**

Run: `cd frontend && npm create vite@latest . -- --template react-ts`, then pin `react@18.3.1` and `react-dom@18.3.1` and run `npm install`.
Run: `npm run build`
Expected: build succeeds.

- [ ] **Step 7: Start PostgreSQL and commit**

Run: `docker compose up -d db`
Expected: container healthy.
Commit with the message `chore: scaffold API, frontend, and local database`.

---

### Task 2: Database schema

**Files:**
- Create: `backend/MusicWeb.Api/Data/AppDbContext.cs`
- Create: `backend/MusicWeb.Api/Domain/*.cs` (one file per entity: `User`, `Session`, `Artist`, `Album`, `Track`, `TrackArtist`, `Genre`, `TrackGenre`, `Playlist`, `PlaylistTrack`, `LikedTrack`, `SavedAlbum`, `FollowedArtist`, `Shelf`, `ShelfItem`)
- Create: EF Core migration `InitialCreate`
- Test: `backend/MusicWeb.Api.Tests/SchemaTests.cs`

**Interfaces:**
- Consumes: Task 1 project
- Produces: `AppDbContext` with `DbSet<User> Users`, `DbSet<Session> Sessions`, and the rest as in spec section 8. `User` has `AuthProvider` (enum `Password | Google`), `ProviderSubject` (string), `Email`, `PasswordHash?`, `EmailVerifiedAt?`, `Role` (enum `Listener | Admin`). `Track` has `IsHidden` (bool) and `DeletedAt`. `Album` and `Artist` have `IsHidden`.

- [ ] **Step 1: Write the failing schema test**

Test that applying migrations to a Testcontainers PostgreSQL database succeeds, and that inserting two `users` rows with the same `(auth_provider, provider_subject)` throws `DbUpdateException`. Also: two rows with the same `Email` but different `AuthProvider` are allowed.

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test backend/MusicWeb.Api.Tests --filter SchemaTests`
Expected: FAIL, no `AppDbContext`.

- [ ] **Step 3: Add entities, `AppDbContext`, and the unique indexes**

Unique index `(auth_provider, provider_subject)` on `users`. Unique index on `lower(email)` filtered to `auth_provider = 'Password'`. Indexes on `tracks(album_id)`, `track_artists(artist_id)`, `playlist_tracks(playlist_id, position)`.

- [ ] **Step 4: Create the migration and run the test**

Run: `dotnet ef migrations add InitialCreate --project backend/MusicWeb.Api`
Run: `dotnet test backend/MusicWeb.Api.Tests --filter SchemaTests`
Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: add database schema and initial migration`.

---

### Task 3: Email and password authentication

**Files:**
- Create: `backend/MusicWeb.Api/Auth/AuthController.cs` (or minimal-API group `/api/auth`)
- Create: `backend/MusicWeb.Api/Auth/PasswordAuthService.cs`
- Create: `backend/MusicWeb.Api/Auth/SessionService.cs`
- Create: `backend/MusicWeb.Api/Email/IEmailSender.cs` and `ConsoleEmailSender.cs` (dev sender that logs links)
- Test: `backend/MusicWeb.Api.Tests/PasswordAuthTests.cs`

**Interfaces:**
- Consumes: `AppDbContext`, `User` from Task 2
- Produces:
  - `POST /api/auth/register` body `{email, password, displayName}` → `202` always (generic response).
  - `POST /api/auth/verify-email` body `{token}` → `204`.
  - `POST /api/auth/login` body `{email, password}` → `204` and sets the session cookie; `401` with generic message on any failure.
  - `POST /api/auth/logout` → `204`, clears cookie, revokes session.
  - `GET /api/auth/me` → `200` user DTO or `401`.
  - `POST /api/auth/forgot-password` body `{email}` → `202` always.
  - `POST /api/auth/reset-password` body `{token, newPassword}` → `204`.
  - `IEmailSender.SendAsync(string to, string subject, string body)`.

- [ ] **Step 1: Write failing tests**

Tests (names and assertions):
- `Register_SameEmailTwice_Returns202AndCreatesOneAccount`
- `Register_WithShortPassword_Returns400`
- `Login_BeforeEmailVerified_Returns401`
- `Login_EmailCaseInsensitive_MatchesSameAccount` (register `User@Mail.com`, verify, login with `user@mail.com` → 204)
- `Login_WrongPassword_ReturnsSameGenericMessageAsUnknownEmail`
- `Session_CookieIsHttpOnlyAndSameSiteLax`
- `Logout_RevokesSession_MeReturns401`
- `ResetToken_ExpiresAfter60Minutes_And_IsSingleUse`

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test backend/MusicWeb.Api.Tests --filter PasswordAuthTests`
Expected: FAIL, endpoints missing.

- [ ] **Step 3: Implement the services and endpoints**

Hash with `PasswordHasher<User>`. Store verification and reset tokens as SHA-256 hashes; the raw token is only in the email. Normalise email with `ToLowerInvariant()` on write and on lookup. Rate limit `login` with ASP.NET Core rate limiting policies keyed by IP and by normalised email.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test backend/MusicWeb.Api.Tests --filter PasswordAuthTests`
Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: email and password authentication`.

---

### Task 4: Anti-forgery and cookie session middleware

**Files:**
- Create: `backend/MusicWeb.Api/Auth/CurrentUserMiddleware.cs`
- Create: `backend/MusicWeb.Api/Auth/AntiForgeryConfig.cs`
- Test: `backend/MusicWeb.Api.Tests/CsrfTests.cs`

**Interfaces:**
- Consumes: `SessionService` from Task 3
- Produces: `CurrentUser` scoped service exposing `User? User` and `bool IsAuthenticated`. All state-changing endpoints under `/api/me` and `/api/admin` require a valid anti-forgery header `X-XSRF-TOKEN`.

- [ ] **Step 1: Write failing tests**

- `StateChangingRequest_WithoutAntiForgeryHeader_Returns400`
- `StateChangingRequest_WithHeader_Succeeds`
- `ExpiredSession_IsRejected`
- `SlidingSession_ExtendsExpiryOnActivity`

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test backend/MusicWeb.Api.Tests --filter CsrfTests`
Expected: FAIL.

- [ ] **Step 3: Implement the middleware and anti-forgery config**

Use `IAntiforgery` for the token; expose the token through `GET /api/auth/csrf` (body `{token}`).

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: anti-forgery and session middleware`.

---

### Task 5: Google sign-in

**Files:**
- Create: `backend/MusicWeb.Api/Auth/GoogleAuthService.cs`
- Create: `backend/MusicWeb.Api/Auth/GoogleAuthEndpoints.cs`
- Test: `backend/MusicWeb.Api.Tests/GoogleAuthTests.cs`

**Interfaces:**
- Consumes: `SessionService`, `AppDbContext`
- Produces:
  - `GET /api/auth/google/start` → `302` to Google with PKCE and `state`.
  - `GET /api/auth/google/callback?code&state` → `302` to `/` with session cookie on success; `302` to `/login?error=google_unverified` if `email_verified=false`.
  - `IGoogleTokenValidator.ValidateAsync(string idToken) -> GoogleIdentity` where `GoogleIdentity(string Sub, string Email, bool EmailVerified, string? Name)`.

- [ ] **Step 1: Write failing tests**

Use a fake `IGoogleTokenValidator`.
- `Callback_NewGoogleSub_CreatesGoogleAccount`
- `Callback_SameSubDifferentEmail_UpdatesEmailAndKeepsAccount`
- `Callback_UnverifiedEmail_IsRejected`
- `Callback_SameEmailAsPasswordAccount_CreatesSeparateAccount`
- `Callback_InvalidState_Returns400`

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Validate `iss`, `aud`, `exp`, and signature via Google's JWKS. Store `ProviderSubject = sub`, `AuthProvider = Google`.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: Google sign-in`.

---

### Task 6: Admin seed and authorisation

**Files:**
- Create: `backend/MusicWeb.Api/Admin/AdminSeeder.cs`
- Create: `backend/MusicWeb.Api/Auth/AdminPolicy.cs`
- Test: `backend/MusicWeb.Api.Tests/AdminTests.cs`

**Interfaces:**
- Consumes: `User`, `PasswordHasher<User>`
- Produces: `AdminSeeder.EnsureAdminAsync(AppDbContext db)` reads `ADMIN_EMAIL` and `ADMIN_PASSWORD` from configuration and creates or updates one `Admin` user with `EmailVerifiedAt` set and `AuthProvider = Password`. Policy name `"Admin"` requires `Role == Admin`.

- [ ] **Step 1: Write failing tests**

- `Seeder_CreatesVerifiedAdmin_Once` (run twice, one row)
- `AdminEndpoint_AsListener_Returns403`
- `AdminEndpoint_AsAdmin_Returns200`

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Seeder runs at startup in Development and on demand via `dotnet run -- seed-admin` in other environments.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: admin seed and admin policy`.

---

### Task 7: Catalog read API

**Files:**
- Create: `backend/MusicWeb.Api/Catalog/CatalogEndpoints.cs`
- Create: `backend/MusicWeb.Api/Catalog/CatalogQueries.cs`
- Create: `backend/MusicWeb.Api/Catalog/Dtos.cs`
- Test: `backend/MusicWeb.Api.Tests/CatalogTests.cs`

**Interfaces:**
- Consumes: Domain entities from Task 2
- Produces:
  - `GET /api/home` → `{shelves: [{id, title, items: [...]}]}` from `shelves` where item is not hidden.
  - `GET /api/search?q=` → `{tracks, albums, artists}`; case-insensitive contains (`ILIKE`), max 20 each.
  - `GET /api/artists/{id}` → artist, top 5 tracks ordered by `plays_count` desc, discography.
  - `GET /api/albums/{id}` → album, ordered tracks with `durationMs`.
  - All responses exclude hidden and soft-deleted tracks, albums, and artists.

- [ ] **Step 1: Write failing tests**

- `Search_IsCaseInsensitive`
- `Search_ExcludesHiddenTracks`
- `ArtistPage_TopTracksOrderedByPlaysDesc`
- `AlbumPage_TracksInTrackNumberOrder`
- `Home_ShelfItemsHiddenAreOmitted`

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Use `EF.Functions.ILike`. Return only DTOs (no entities).

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: catalog read endpoints`.

---

### Task 8: Admin upload pipeline with preview cut

**Files:**
- Create: `backend/MusicWeb.Api/Admin/UploadEndpoints.cs`
- Create: `backend/MusicWeb.Api/Media/AudioValidator.cs`
- Create: `backend/MusicWeb.Api/Media/PreviewCutter.cs` (runs `ffmpeg -i <in> -t 30 -c copy <out>`)
- Create: `backend/MusicWeb.Api/Media/IMediaStorage.cs` and `LocalMediaStorage.cs`
- Test: `backend/MusicWeb.Api.Tests/UploadTests.cs`

**Interfaces:**
- Consumes: `Admin` policy from Task 6, `Track` entity
- Produces:
  - `POST /api/admin/tracks` multipart: `file` (audio), `cover` (optional image), `title`, `albumId`, `artistIds`, `genreIds`, `trackNumber`. Returns `201` with track DTO.
  - `AudioValidator.Validate(Stream content, string fileName, long length) -> ValidationResult` checks extension in `{.mp3, .m4a}`, length `<= 50 * 1024 * 1024`, and magic bytes (MP3: `ID3` or `0xFF 0xFB`/`0xFF 0xF3`; M4A: `ftyp` at offset 4).
  - `IMediaStorage.SaveAsync(string key, Stream content) -> Task`; keys: `full/{trackId}.{ext}` and `preview/{trackId}.m4a`.

- [ ] **Step 1: Write failing tests**

- `Upload_ExeRenamedToMp3_Returns400_AndFfmpegNotCalled`
- `Upload_Over50MB_Returns413`
- `Upload_ValidMp3_CreatesFullAndPreviewFiles`
- `Upload_NonAdmin_Returns403`
- `Preview_IsAtMost30Seconds` (use `ffprobe` in the test to check duration ≤ 30.1 s)

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Validate before writing to disk. Use a fixed sample audio file in `backend/MusicWeb.Api.Tests/Fixtures/`. Require `ffmpeg` on PATH; document in README.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: admin audio upload and preview cut`.

---

### Task 9: Streaming endpoint with entitlement and range requests

**Files:**
- Create: `backend/MusicWeb.Api/Media/StreamEndpoints.cs`
- Test: `backend/MusicWeb.Api.Tests/StreamTests.cs`

**Interfaces:**
- Consumes: `CurrentUser` (Task 4), `IMediaStorage` (Task 8)
- Produces: `GET /api/tracks/{id}/stream` supports `Range`. Guest or unverified: serves `preview/{id}.m4a` with `Content-Type: audio/mp4`. Signed-in verified: serves `full/{id}`. Returns `404` for hidden or deleted tracks.

- [ ] **Step 1: Write failing tests**

- `Stream_Guest_ReceivesPreviewFileOnly`
- `Stream_SignedIn_ReceivesFullFile`
- `Stream_RangeRequest_Returns206WithCorrectContentRange`
- `Stream_HiddenTrack_Returns404`
- `Stream_Guest_CannotGetFullFileByRangeRequest` (range requests still use the preview file)

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Use `Results.File(stream, contentType, enableRangeProcessing: true)`. Entitlement is checked on every request, including range requests.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: streaming endpoint with preview entitlement`.

---

### Task 10: Library, playlists, and follows

**Files:**
- Create: `backend/MusicWeb.Api/Library/LibraryEndpoints.cs`
- Create: `backend/MusicWeb.Api/Library/PlaylistService.cs`
- Test: `backend/MusicWeb.Api.Tests/LibraryTests.cs`

**Interfaces:**
- Consumes: `CurrentUser`, `AppDbContext`
- Produces (all under `/api/me`, all require sign-in and anti-forgery header):
  - `GET|PUT|DELETE /api/me/liked/{trackId}`
  - `GET|PUT|DELETE /api/me/saved-albums/{albumId}`
  - `GET|PUT|DELETE /api/me/follows/{artistId}`
  - `GET /api/me/playlists`, `POST /api/me/playlists` `{name}`, `PATCH /api/me/playlists/{id}` `{name}`, `DELETE /api/me/playlists/{id}`
  - `POST /api/me/playlists/{id}/tracks` `{trackId, position?}`, `DELETE /api/me/playlists/{id}/tracks/{trackId}`, `PUT /api/me/playlists/{id}/order` `{trackIds: []}`
  - `PlaylistService.AddTrackAsync(...)` enforces 500 tracks per playlist and 200 playlists per account (`409` on breach).

- [ ] **Step 1: Write failing tests**

- `Playlist_501stTrack_Returns409`
- `Playlist_201stPlaylist_Returns409`
- `Playlist_ContainingHiddenTrack_ListsItWithoutCrashing_AndSkipsItInPlayback` (returns track with `isAvailable: false`)
- `Library_RequiresSignIn_Returns401ForGuest`
- `Follow_Twice_IsIdempotent`

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Playlist positions are contiguous integers; rebuild on delete. Liked and saved items use composite primary keys.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: library, playlists, and follows`.

---

### Task 11: Frontend shell, design tokens, and auth pages

**Files:**
- Create: `frontend/src/theme/tokens.css` (colours from `cadence_design_system.md` as CSS variables on `:root`, dark default, `[data-theme="light"]` override)
- Create: `frontend/src/app/AppShell.tsx` (left sidebar, main, right panel, bottom player slot; collapses to single column under 768 px)
- Create: `frontend/src/auth/AuthProvider.tsx`, `frontend/src/auth/api.ts`
- Create: `frontend/src/pages/LoginPage.tsx`, `RegisterPage.tsx`, `VerifyEmailPage.tsx`, `ForgotPasswordPage.tsx`, `ResetPasswordPage.tsx`
- Test: `frontend/src/auth/AuthProvider.test.tsx`, `frontend/src/pages/LoginPage.test.tsx`

**Interfaces:**
- Consumes: auth endpoints from Tasks 3 and 5
- Produces: `useAuth()` returns `{user: User | null, status: 'loading' | 'guest' | 'signedIn', login, logout, refresh}`. `User = {id, email, displayName, role}`.

- [ ] **Step 1: Write failing tests**

- `LoginPage_ShowsGenericErrorOnFailure`
- `AuthProvider_GuestWhenMeReturns401`
- `RegisterPage_SameMessageForExistingEmail` (mock returns 202 regardless)

- [ ] **Step 2: Run to verify they fail**

Run: `cd frontend && npx vitest run src/auth`
Expected: FAIL.

- [ ] **Step 3: Implement**

Fetch with `credentials: 'include'`. Read `XSRF` token from `GET /api/auth/csrf` and send it as `X-XSRF-TOKEN` on writes. Load fonts from Google Fonts. Use the tokens from the design system; no hard-coded colours in components.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS. Run `npm run build` too.

- [ ] **Step 5: Commit**

Commit with `feat: frontend shell and authentication pages`.

---

### Task 12: Browse pages

**Files:**
- Create: `frontend/src/pages/HomePage.tsx`, `SearchPage.tsx`, `ArtistPage.tsx`, `AlbumPage.tsx`
- Create: `frontend/src/api/catalog.ts`
- Test: `frontend/src/pages/SearchPage.test.tsx`, `frontend/src/pages/AlbumPage.test.tsx`

**Interfaces:**
- Consumes: catalog endpoints from Task 7
- Produces: `usePlayer().playAlbum(album, startIndex)`, `usePlayer().playTrack(track)` (used by Task 13).

- [ ] **Step 1: Write failing tests**

- `SearchPage_EmptyQuery_ShowsRecentSearchesFromLocalStorage`
- `AlbumPage_ShowsDurationAsMSS`
- `ArtistPage_FollowButton_RedirectsGuestToLogin`

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Use TanStack Query. Store recent searches in `localStorage` in a try/catch, capped at 10.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: browse pages`.

---

### Task 13: Player with 30-second guest limit and queue

**Files:**
- Create: `frontend/src/player/PlayerProvider.tsx`
- Create: `frontend/src/player/PlayerBar.tsx`
- Create: `frontend/src/player/NowPlayingPanel.tsx`
- Create: `frontend/src/player/PreviewLimitModal.tsx`
- Test: `frontend/src/player/PlayerProvider.test.tsx`

**Interfaces:**
- Consumes: `useAuth()` (Task 11), `GET /api/tracks/{id}/stream` (Task 9)
- Produces: `usePlayer()` with `{current, queue, isPlaying, position, play(), pause(), next(), previous(), enqueue(track), clearQueue()}`. The queue is kept in memory and is preserved across sign-in.

- [ ] **Step 1: Write failing tests**

- `Guest_PlaybackStopsAt30Seconds_AndShowsModal`
- `Guest_SeekPastPreviewEnd_StillStopsAt30` (sets `currentTime` to 100 and expects the stop)
- `Guest_ReloadDuringPreview_NextPlayStartsFromPreviewAgain`
- `SignIn_KeepsQueue_ButNotInPlayerHistory`

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Use a single `HTMLAudioElement`. The 30-second stop is a UI behaviour; the server guarantees the file is only 30 seconds long for guests.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: player with preview limit and queue`.

---

### Task 14: Library and playlist UI

**Files:**
- Create: `frontend/src/pages/LibraryPage.tsx`, `PlaylistPage.tsx`, `LikedSongsPage.tsx`
- Create: `frontend/src/components/AddToPlaylistMenu.tsx`
- Test: `frontend/src/pages/PlaylistPage.test.tsx`

**Interfaces:**
- Consumes: library endpoints (Task 10), `useAuth()`
- Produces: none used by later tasks.

- [ ] **Step 1: Write failing tests**

- `PlaylistPage_UnavailableTrack_ShowsGreyedRowWithoutCrash`
- `PlaylistPage_DragReorder_CallsOrderEndpoint`
- `CreatePlaylist_At200Limit_ShowsMessage`

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Use `@dnd-kit/core` and `@dnd-kit/sortable` for drag and drop. Show the 500-track and 200-playlist limits in the UI.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: library and playlist UI`.

---

### Task 15: Admin upload page

**Files:**
- Create: `frontend/src/pages/admin/AdminUploadPage.tsx`
- Create: `frontend/src/pages/admin/AdminRoute.tsx`
- Test: `frontend/src/pages/admin/AdminUploadPage.test.tsx`

**Interfaces:**
- Consumes: `POST /api/admin/tracks` (Task 8), `useAuth()`
- Produces: none.

- [ ] **Step 1: Write failing tests**

- `AdminRoute_ListenerIsRedirected`
- `UploadForm_RejectsFileOver50MBBeforeRequest`
- `UploadForm_ShowsServerErrorForWrongFileType`

- [ ] **Step 2: Run to verify they fail**

Expected: FAIL.

- [ ] **Step 3: Implement**

Client-side size check is a convenience only; the server check in Task 8 is authoritative.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Commit with `feat: admin upload page`.

---

### Task 16: End-to-end checks and README

**Files:**
- Create: `e2e/guest-preview.spec.ts`, `e2e/signed-in-playback.spec.ts` (Playwright)
- Create: `README.md` (setup: Docker, `ffmpeg`, `dotnet`, `npm`, env vars `ADMIN_EMAIL`, `ADMIN_PASSWORD`, Google client settings)

**Interfaces:**
- Consumes: everything above
- Produces: none.

- [ ] **Step 1: Write the failing E2E scenarios**

- Guest opens an album, plays a track, hears it stop at 30 seconds, sees the sign-in modal.
- Admin uploads a sample MP3, signs out, guest plays it (preview only); admin plays it (full).
- Register, verify via the dev email log, sign in, add a track to a playlist, sign out, sign in again, playlist still there.

- [ ] **Step 2: Run to verify they fail**

Run: `npx playwright test`
Expected: FAIL until the stack is running.

- [ ] **Step 3: Fix anything the scenarios expose**

- [ ] **Step 4: Run all suites**

Run: `dotnet test backend && (cd frontend && npx vitest run && npm run build) && npx playwright test`
Expected: all PASS.

- [ ] **Step 5: Commit**

Commit with `test: end-to-end scenarios and setup README`.

---

## Self-review notes

- Spec coverage: sections 5 (auth), 6 (playback), 7 (features), 8 (data), 9 (API), 10 (errors), 11 (tests) map to Tasks 2–16. Section 13 decisions appear in Global Constraints and the tasks that use them.
- Type names match across tasks: `CurrentUser`, `IMediaStorage`, `IGoogleTokenValidator`, `usePlayer`, `useAuth`.
- Review Focus items 1–5 each have a named test in Tasks 9, 3, 5, 10, 8.
