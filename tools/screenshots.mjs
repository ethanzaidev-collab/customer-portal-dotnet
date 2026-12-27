// Takes the pictures in docs/images from the running system. Usage: see tools/screenshots.sh
import { createRequire } from 'node:module'
const { chromium } = createRequire(new URL('../web/package.json', import.meta.url))('@playwright/test')

const portal = `http://localhost:${process.env.PORTAL_PORT ?? 8350}`
const erp = `http://localhost:${process.env.ERP_PORT ?? 8351}/stand-in`
const out = process.argv[2] ?? 'docs/images'
const browser = await chromium.launch({ channel: 'chrome' })

async function signIn(name, viewport = { width: 1440, height: 900 }) {
  const context = await browser.newContext({ viewport, deviceScaleFactor: 2, timezoneId: 'Europe/Berlin' })
  const page = await context.newPage()
  await page.goto(portal)
  await page.getByRole('button', { name }).click()
  await page.getByRole('button', { name: 'Sign out' }).waitFor()
  return page
}
const post = (path) => fetch(erp + path, { method: 'POST' })
const shot = async (page, name) => {
  await page.evaluate(() => document.fonts.ready)
  await page.waitForTimeout(700)
  await page.screenshot({ path: `${out}/${name}.png` })
}

// 1. The order list while the ERP is down: the data is there, with its date.
const anna = await signIn('Anna Reuter')
await anna.locator('a.row').first().waitFor()
await post('/orders/12400105/delay/6')
await anna.goto(`${portal}/orders/12400105`)
await anna.getByText(/confirmed date moved from/).first().waitFor({ timeout: 60_000 })
await shot(anna, 'order')
await post('/mode/down')
await anna.goto(`${portal}/orders`)
await anna.getByText('not answering').waitFor({ timeout: 120_000 })
await shot(anna, 'orders-erp-down')
await post('/mode/normal')

// 2. Two colleagues, one request.
const ines = await signIn('Ines Falk')
await ines.goto(`${portal}/support/requests/1004`)
const jonas = await signIn('Jonas Wirth')
await jonas.goto(`${portal}/support/requests/1004`)
await jonas.getByLabel('Status').waitFor()
await ines.getByLabel('Status').selectOption('waiting')
await ines.getByLabel('Assigned to').selectOption({ label: 'Ines Falk (you)' })
await ines.getByLabel('Message to the customer').fill('Which items do you need first? We can send some of them ahead.')
await ines.getByRole('button', { name: 'Save and send to customer' }).click()
await ines.getByText('Saved.').waitFor()
await jonas.getByLabel('Status').selectOption('inProgress')
await jonas.getByLabel('Assigned to').selectOption({ label: 'Jonas Wirth (you)' })
await jonas.getByLabel('Message to the customer').fill('We are looking into a part delivery and will write again tomorrow.')
await jonas.getByRole('button', { name: 'Save and send to customer' }).click()
await jonas.getByRole('heading', { name: 'This request changed' }).waitFor()
await shot(jonas, 'conflict')
await browser.close()
