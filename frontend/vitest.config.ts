import { defineConfig } from 'vitest/config'

// Separate from vite.config.ts: vitest bundles its own vite, so sharing the React plugin mistypes.
export default defineConfig({
  esbuild: { jsx: 'automatic' },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    // Playwright specs live in e2e/ and run with `npm run e2e`, not under vitest.
    exclude: ['**/node_modules/**', 'e2e/**'],
  },
})
