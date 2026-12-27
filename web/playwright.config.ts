import { defineConfig } from '@playwright/test'

export default defineConfig({
  testDir: 'e2e',
  // One after the other: the tests switch the same ERP on and off.
  workers: 1,
  timeout: 30_000,
  expect: { timeout: 10_000 },
  reporter: 'list',
  use: {
    baseURL: `http://localhost:${process.env.PORTAL_PORT ?? '8355'}`,
    channel: 'chrome',
    timezoneId: 'Europe/Berlin',
    viewport: { width: 1280, height: 860 },
  },
})
