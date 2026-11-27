import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { defineConfig } from '@playwright/test'
import { ADMIN, API_URL, MEDIA_ROOT, WEB_URL } from './e2e/env'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
// This file lives in frontend/, next to e2e/. The backend is run from the repository root.
const root = path.resolve(__dirname, '..')

// Local test values only: the e2e database is dropped and recreated on every run.
const backendEnv = {
  ASPNETCORE_ENVIRONMENT: 'Development',
  ASPNETCORE_URLS: API_URL,
  ConnectionStrings__Default: 'Host=localhost;Port=5432;Database=musicweb_e2e;Username=musicweb;Password=musicweb',
  ADMIN_EMAIL: ADMIN.email,
  ADMIN_PASSWORD: ADMIN.password,
  Auth__PublicBaseUrl: WEB_URL,
  // Retries and repeated local runs sign the same accounts in more often than a person would.
  Auth__RateLimit__LoginPerEmailPermitLimit: '100',
  Auth__RateLimit__LoginPerIpPermitLimit: '500',
  Auth__RateLimit__AuthPerIpPermitLimit: '500',
  Media__Root: MEDIA_ROOT,
  E2E_DB_NAME: 'musicweb_e2e',
}

export default defineConfig({
  testDir: path.join(__dirname, 'e2e'),
  fullyParallel: false,
  workers: 1, // one shared database and backend
  timeout: 120_000,
  expect: { timeout: 10_000 },
  reporter: [['list']],
  use: {
    baseURL: WEB_URL,
    // The installed Google Chrome (MP3 and AAC support); no Playwright browser download.
    channel: 'chrome',
    headless: true,
    launchOptions: { args: ['--autoplay-policy=no-user-gesture-required', '--mute-audio'] },
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'setup', testMatch: /seed\.setup\.ts/ },
    { name: 'e2e', testMatch: /\.spec\.ts/, dependencies: ['setup'] },
  ],
  webServer: [
    {
      command: 'bash e2e/start-backend.sh',
      cwd: __dirname,
      url: `${API_URL}/api/health`,
      env: backendEnv,
      timeout: 240_000,
      reuseExistingServer: false,
    },
    {
      command: 'npm run dev -- --port 5173 --strictPort',
      cwd: __dirname,
      url: WEB_URL,
      timeout: 60_000,
      reuseExistingServer: false,
    },
  ],
})
