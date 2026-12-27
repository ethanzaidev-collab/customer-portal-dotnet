import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [vue()],
  // The portal's Content-Security-Policy allows files only, no data: fonts.
  build: { assetsInlineLimit: 0 },
  server: { port: 8354, proxy: { '/api': 'http://localhost:8350' } },
  test: { include: ['src/**/*.test.ts'] },
})
