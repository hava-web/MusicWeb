# MusicWeb

## Requirements

- .NET SDK 11
- Docker (PostgreSQL via `docker compose up -d db`; the backend tests use Testcontainers)
- **FFmpeg** (`ffmpeg` and `ffprobe` on `PATH`). The admin upload (`POST /api/admin/tracks`) runs
  `ffprobe` to read the duration and `ffmpeg` to cut the 30-second preview. Install with
  `brew install ffmpeg` (macOS) or `apt install ffmpeg` (Debian/Ubuntu). Other locations can be set with
  `Media:FfmpegPath` / `Media:FfprobePath`. The upload tests need it too.

## Media storage

Uploaded files are stored under `Media:Root`, relative to the API content root. The code default is
`./media`; `appsettings.json` sets `../media` (that is, `backend/media/`, git-ignored) because on a
case-insensitive file system `./media` would be the source folder `MusicWeb.Api/Media/`. Layout:
`full/{trackId}.{mp3|m4a}`, `preview/{trackId}.m4a`, `cover/{trackId}.{jpg|png}`.
