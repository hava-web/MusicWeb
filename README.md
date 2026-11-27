# MusicWeb

A music streaming web app: a .NET 11 API (`backend/`), a React + Vite frontend (`frontend/`), PostgreSQL in
Docker, and Playwright end-to-end checks (`frontend/e2e/`).

## Requirements

- **Docker** with Compose: PostgreSQL runs from `docker-compose.yml` (service `db`); the backend tests use
  Testcontainers, so Docker must be running for them too.
- **.NET SDK 11** (`dotnet --version`).
- **FFmpeg** (`ffmpeg` and `ffprobe` on `PATH`). The admin upload (`POST /api/admin/tracks`) runs
  `ffprobe` to read the duration and `ffmpeg` to cut the 30-second preview. Install with
  `brew install ffmpeg` (macOS) or `apt install ffmpeg` (Debian/Ubuntu). Other locations can be set with
  `Media:FfmpegPath` / `Media:FfprobePath`. The upload tests need it too.
- **Node.js 20.19+ and npm** for the frontend and the E2E runner.
- **Google Chrome** installed, for the E2E checks (they use the installed Chrome, not a Playwright download).

## Configuration

Settings are read from `appsettings.json`, then environment variables (`:` becomes `__` in a variable
name, for example `Google__ClientId`), then the command line.

| Setting | Purpose |
| --- | --- |
| `ADMIN_EMAIL`, `ADMIN_PASSWORD` | The single admin account, created or promoted at startup (password 8 to 256 characters). Required outside Development; in Development a missing value only logs a warning. Never commit real values. |
| `ConnectionStrings:Default` | PostgreSQL connection. Default: the compose database `musicweb` on `localhost:5432`. |
| `Auth:PublicBaseUrl` | Base URL of the web app, used in emailed links. Default `http://localhost:5173`. |
| `Google:ClientId`, `Google:ClientSecret` | OAuth client for "Tiếp tục với Google" (a Google Cloud "Web application" client). Without them Google sign-in is disabled. |
| `Google:RedirectUri` | The redirect URI registered with Google. Default `{Auth:PublicBaseUrl}/api/auth/google/callback`, that is `http://localhost:5173/api/auth/google/callback` in development. |
| `Media:Root` | Where uploaded files are stored (see below). |

For local development keep secrets out of the repository, for example with user secrets:

```sh
cd backend/MusicWeb.Api
dotnet user-secrets init
dotnet user-secrets set ADMIN_EMAIL admin@example.test
dotnet user-secrets set ADMIN_PASSWORD 'a-local-password'
dotnet user-secrets set Google:ClientId '...apps.googleusercontent.com'
dotnet user-secrets set Google:ClientSecret '...'
```

## Run locally

```sh
docker compose up -d db                      # PostgreSQL on localhost:5432
dotnet run --project backend/MusicWeb.Api    # API on http://localhost:5080 (migrates and seeds the admin at startup)
cd frontend && npm install && npm run dev    # web app on http://localhost:5173, proxies /api to :5080
```

In Development the email sender is a console sender: verification and password-reset links are written to
the backend log instead of being emailed. `dotnet run --project backend/MusicWeb.Api -- seed-admin`
migrates, seeds the admin and exits.

## Tests

```sh
dotnet test backend/MusicWeb.Api.Tests            # backend (needs Docker and FFmpeg)
cd frontend && npx vitest run && npm run build    # frontend unit tests and type-checked build
cd frontend && npm install && npm run e2e         # end-to-end, from frontend/
```

The E2E run (`playwright.config.ts`, Playwright 1.65.1) starts the whole stack itself, so stop any backend on
port 5080 and Vite server on 5173 first. Each run:

1. `frontend/e2e/start-backend.sh` starts the compose database, drops and recreates a dedicated database
   `musicweb_e2e`, empties `frontend/e2e/.media/`, runs `seed-admin` (migrate and create the admin
   `admin@local.test` with a throwaway password set in `frontend/e2e/env.ts`), inserts the catalog rows from
   `frontend/e2e/seed.sql` (one artist, two albums, one genre: there are no admin endpoints for these), then runs
   the API on port 5080 with its output in `frontend/e2e/.logs/backend.log`.
2. Vite is started on port 5173.
3. `frontend/e2e/seed.setup.ts` uploads `backend/MusicWeb.Api.Tests/Fixtures/sample-40s.mp3` through the admin form.
4. The scenarios run in the installed Google Chrome (`channel: 'chrome'`), headless:
   - `guest-preview.spec.ts`: a guest plays a track from an album, playback stops at 30 seconds and the
     sign-in prompt opens.
   - `signed-in-playback.spec.ts`: the admin uploads an MP3; a guest then gets the 30-second preview and the
     admin the full file. A new user registers, verifies through the link read from the backend log, signs
     in, adds a track to a playlist, signs out and in again, and the playlist still holds the track.

`frontend/e2e/.logs/`, `frontend/e2e/.media/`, `test-results/` and `playwright-report/` are git-ignored.

## Media storage

Uploaded files are stored under `Media:Root`, relative to the API content root. The code default is
`./media`; `appsettings.json` sets `../media` (that is, `backend/media/`, git-ignored) because on a
case-insensitive file system `./media` would be the source folder `MusicWeb.Api/Media/`. Layout:
`full/{trackId}.{mp3|m4a}`, `preview/{trackId}.m4a`, `cover/{trackId}.{jpg|png}`.

## Known gaps

- **No genre endpoint**: genres cannot be created or listed through the API or the admin UI; they are
  inserted in the database (the admin upload form takes genre ids). The same holds for artists and albums.
- **No image endpoint**: covers are stored on upload, but no endpoint serves cover or artist images yet,
  so the UI shows placeholder covers.
- **Google sign-in is not covered by the E2E checks** (it needs a real Google account); it is covered by the
  backend tests with a fake token validator only.
- **Migrations run automatically at startup** in every environment (a deliberate MVP choice: a bad
  migration blocks startup).
- In Development the anti-forgery cookie follows the request scheme, so the API works over plain
  `http://localhost:5080`; elsewhere it is always `Secure`.
