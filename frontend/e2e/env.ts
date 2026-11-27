import path from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = path.dirname(fileURLToPath(import.meta.url))

export const API_URL = 'http://localhost:5080'
export const WEB_URL = 'http://localhost:5173'

/** Throwaway local credentials, seeded into the e2e database only. */
export const ADMIN = { email: 'admin@local.test', password: 'e2e-throwaway-admin-pw' }

export const LOG_FILE = path.join(__dirname, '.logs', 'backend.log')
export const MEDIA_ROOT = path.join(__dirname, '.media')
export const SAMPLE_MP3 = path.join(__dirname, '..', '..', 'backend', 'MusicWeb.Api.Tests', 'Fixtures', 'sample-40s.mp3')

/** Fixed ids from seed.sql. */
export const SEED = {
  artist: { id: 'e2e00000-0000-4000-8000-000000000001', name: 'E2E Nghệ sĩ' },
  previewAlbum: { id: 'e2e00000-0000-4000-8000-000000000011', title: 'E2E Preview Album' },
  uploadAlbum: { id: 'e2e00000-0000-4000-8000-000000000012', title: 'E2E Upload Album' },
  genre: { id: 'e2e00000-0000-4000-8000-000000000021', name: 'E2E Pop' },
}

/** Uploaded by seed.setup.ts into the preview album. */
export const PREVIEW_TRACK_TITLE = 'E2E Preview Track'
