import { defineConfig } from 'vitest/config'

// Separate from vite.config.ts: vitest bundles its own vite, so sharing the React plugin mistypes.
export default defineConfig({
  esbuild: { jsx: 'automatic' },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
  },
})
