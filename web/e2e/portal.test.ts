import { expect, test as base, type Browser, type Page } from '@playwright/test'

const erp = `http://localhost:${process.env.ERP_PORT ?? '8356'}/stand-in`

/** Every test also fails on an error in the console, which is where a violation of the Content-Security-Policy shows. */
const test = base.extend<{ watched: void }>({
  watched: [
    async ({ page }, use) => {
      const errors = listen(page)
      await use()
      expect(errors).toEqual([])
    },
    { auto: true },
  ],
})

function listen(page: Page): string[] {
  const errors: string[] = []
  page.on('pageerror', (e) => errors.push(e.message))
  page.on('console', (m) => {
    // Chrome logs every 4xx answer. Those are asked for here.
    if (m.type() === 'error' && !m.text().startsWith('Failed to load resource')) errors.push(m.text())
  })
  return errors
}

async function signIn(page: Page, name: string) {
  await page.goto('/')
  await page.getByRole('button', { name }).click()
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible()
}

async function another(browser: Browser, name: string): Promise<Page> {
  const page = await (await browser.newContext()).newPage()
  await signIn(page, name)
  return page
}

async function mode(value: string) {
  expect((await fetch(`${erp}/mode/${value}`, { method: 'POST' })).ok).toBe(true)
}

test.afterEach(() => mode('normal'))

test('a customer signs in, finds an order and sees where it is', async ({ page }) => {
  await signIn(page, 'Anna Reuter')
  await expect(page.getByRole('heading', { name: 'Orders' })).toBeVisible()
  await page.getByRole('button', { name: 'All' }).click()
  await page.getByPlaceholder('Order or purchase order number').fill('bm-26-4128')
  await expect(page.locator('a.row')).toHaveCount(1)
  await page.getByRole('link', { name: '12400104' }).click()
  await expect(page.getByRole('heading', { name: 'Order 12400104' })).toBeVisible()
  await expect(page.getByText('EUR 1,761.04')).toBeVisible()
  await expect(page.getByText('Partly shipped').first()).toBeVisible()
})

test('typing the address of a foreign order or request shows nothing of it', async ({ page }) => {
  await signIn(page, 'Marco Vieri')
  await page.goto('/orders/12400104')
  await expect(page.getByRole('alert')).toHaveText('There is no such order in your account')
  await page.goto('/requests/1002')
  await expect(page.getByRole('alert')).toHaveText('There is no such request in your account')
  await page.goto('/support')
  await expect(page).toHaveURL(/\/orders$/)
  await expect(page.getByText('Brennholt')).toHaveCount(0)
})

test('when the ERP goes away the page says how old the data is, and recovers by itself', async ({ page }) => {
  await signIn(page, 'Anna Reuter')
  await expect(page.getByText(/^Order data from today/)).toBeVisible()
  await mode('down')
  await expect(page.getByText(/Our order system is not answering. You see your orders as of today, \d\d:\d\d/)).toBeVisible({ timeout: 25_000 })
  await expect(page.locator('a.row').first()).toBeVisible()

  await page.goto('/orders/12400105')
  await expect(page.getByText('not answering')).toBeVisible()
  await page.getByRole('link', { name: 'Report a problem' }).click()
  await page.getByLabel('What kind').selectOption('other')
  await page.getByLabel('In one line').fill('Sent while the ERP was away')
  await page.getByLabel('What happened?').fill('This has to work without the ERP.')
  await page.getByRole('button', { name: 'Send to support' }).click()
  await expect(page.getByRole('heading', { name: 'Sent while the ERP was away' })).toBeVisible()

  await mode('normal')
  await page.goto('/orders')
  await expect(page.getByText(/^Order data from today/)).toBeVisible({ timeout: 25_000 })
})

test('a new date in the ERP reaches an open page', async ({ page }) => {
  await signIn(page, 'Anna Reuter')
  await page.goto('/orders/12400105')
  await expect(page.getByText('Nothing since this order appeared here')).toBeVisible()
  await fetch(`${erp}/orders/12400105/delay/6`, { method: 'POST' })
  await expect(page.getByText(/confirmed date moved from/).first()).toBeVisible({ timeout: 25_000 })
  await expect(page.getByText('6 days later than you asked').first()).toBeVisible()
})

test('pressing send twice reports once, and so does filling in the form again', async ({ page }) => {
  await signIn(page, 'Marco Vieri')
  const fill = async () => {
    await page.goto('/requests/new')
    await page.getByLabel('What kind').selectOption('damaged')
    await page.getByLabel('In one line').fill('Pallet wrapped badly')
    await page.getByLabel('What happened?').fill('The film was torn on one side.')
  }
  await fill()
  const sent: string[] = []
  page.on('request', (r) => r.method() === 'POST' && sent.push(r.url()))
  // Two submits in one go, faster than the button can lock itself.
  await page.locator('form').evaluate((form: HTMLFormElement) => {
    form.requestSubmit()
    form.requestSubmit()
  })
  await expect(page.getByRole('heading', { name: 'Pallet wrapped badly' })).toBeVisible()
  expect(sent).toHaveLength(2)

  await fill()
  await page.getByRole('button', { name: 'Send to support' }).click()
  await expect(page.getByText('Your company has already reported exactly this.')).toBeVisible()
  await page.goto('/requests')
  await expect(page.getByRole('link', { name: 'Pallet wrapped badly' })).toHaveCount(1)
})

test('a lost answer can be sent again without a second request', async ({ page }) => {
  await signIn(page, 'Helen Dace')
  await page.goto('/requests/new')
  await page.getByLabel('What kind').selectOption('other')
  await page.getByLabel('In one line').fill('Lost on the way back')
  await page.getByLabel('What happened?').fill('The portal got it, the browser did not hear about it.')
  await page.route('**/api/requests', async (route) => {
    await route.fetch()
    await route.abort()
  }, { times: 1 })
  await page.getByRole('button', { name: 'Send to support' }).click()
  await expect(page.getByText('It is safe to send the same thing twice')).toBeVisible()
  await page.getByRole('button', { name: 'Send to support' }).click()
  await expect(page.getByRole('heading', { name: 'Lost on the way back' })).toBeVisible()
  await page.goto('/requests')
  await expect(page.getByRole('link', { name: 'Lost on the way back' })).toHaveCount(1)
})

test('of two colleagues the second is told, keeps the text and decides', async ({ page, browser }) => {
  await signIn(page, 'Ines Falk')
  const jonas = await another(browser, 'Jonas Wirth')
  await page.goto('/support/requests/1004')
  await jonas.goto('/support/requests/1004')
  await expect(jonas.getByLabel('Status')).toBeVisible()

  await page.getByLabel('Status').selectOption('waiting')
  await page.getByLabel('Message to the customer').fill('Which items do you need first?')
  await page.getByRole('button', { name: 'Save and send to customer' }).click()
  await expect(page.getByText('Saved.')).toBeVisible()

  await jonas.getByLabel('Status').selectOption('inProgress')
  await jonas.getByLabel('Message to the customer').fill('We are looking into a part delivery.')
  await jonas.getByRole('button', { name: 'Save and send to customer' }).click()
  await expect(jonas.getByRole('heading', { name: 'This request changed while you had it open' })).toBeVisible()
  await expect(jonas.locator('.clash')).toContainText('Which items do you need first?')

  await jonas.getByRole('button', { name: 'Take the current state, keep my text' }).click()
  await expect(jonas.getByLabel('Status')).toHaveValue('waiting')
  await expect(jonas.getByLabel('Message to the customer')).toHaveValue('We are looking into a part delivery.')
  await jonas.getByRole('button', { name: 'Save and send to customer' }).click()
  await expect(jonas.getByText('Saved.')).toBeVisible()
  await expect(jonas.locator('.talk')).toContainText('Which items do you need first?')

  // And the other way: put mine on top, knowingly.
  await page.getByLabel('Assigned to').selectOption({ label: 'Ines Falk (you)' })
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await page.getByRole('button', { name: 'Save mine on top' }).click()
  await expect(page.getByText('Saved.')).toBeVisible()
  await expect(page.locator('.talk')).toContainText('We are looking into a part delivery.')
})

test('a note stays inside support', async ({ page, browser }) => {
  await signIn(page, 'Ines Falk')
  await page.goto('/support/requests/1003')
  await page.getByLabel('Keep this text inside support').check()
  await page.getByLabel('Note for support only').fill('INTERNAL ask finance first')
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(page.locator('.talk')).toContainText('INTERNAL ask finance first')
  const marco = await another(browser, 'Marco Vieri')
  await marco.goto('/requests/1003')
  await expect(marco.getByRole('heading', { name: 'Certificates of origin' })).toBeVisible()
  await expect(marco.getByText('INTERNAL')).toHaveCount(0)
})

test('hostile text is shown as text, to customers and to support', async ({ page, browser }) => {
  const nasty = '<img src=x onerror="document.title=1"><script>document.title=2</script>{{ 7*7 }} [x](javascript:alert(1))'
  await signIn(page, 'Helen Dace')
  await page.goto('/requests/new')
  await page.getByLabel('What kind').selectOption('other')
  await page.getByLabel('In one line').fill(nasty)
  await page.getByLabel('What happened?').fill(nasty)
  await page.getByRole('button', { name: 'Send to support' }).click()
  await expect(page.locator('h1')).toHaveText(nasty)
  await expect(page.locator('.talk .pre')).toHaveText(nasty)
  const ines = await another(browser, 'Ines Falk')
  const errors = listen(ines)
  await ines.getByRole('link', { name: nasty }).click()
  await expect(ines.locator('h1')).toHaveText(nasty)
  for (const p of [page, ines]) {
    await expect(p).toHaveTitle('Torvane Linear customer portal')
    expect(await p.locator('main img, main script').count()).toBe(0)
  }
  expect(errors).toEqual([])
})

test('an ended session leads to the sign-in page and back again', async ({ page, context }) => {
  await signIn(page, 'Anna Reuter')
  await page.goto('/orders/12400104')
  await context.clearCookies()
  await page.reload()
  await expect(page).toHaveURL(/sign-in\?to=\/orders\/12400104/)
  await page.getByRole('button', { name: 'Anna Reuter' }).click()
  await expect(page.getByRole('heading', { name: 'Order 12400104' })).toBeVisible()

  await context.clearCookies()
  await page.goto('/sign-in?to=//evil.example')
  await page.getByRole('button', { name: 'Anna Reuter' }).click()
  await expect(page).toHaveURL(/localhost:\d+\/orders$/)
})

test('nothing sticks out on a phone, and the keyboard is enough', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  await page.goto('/')
  await page.getByLabel('Email').focus()
  await page.keyboard.type('anna.reuter@brennholt.example')
  await page.keyboard.press('Tab')
  await page.keyboard.type('demo-only')
  await page.keyboard.press('Enter')
  await expect(page.getByRole('heading', { name: 'Orders' })).toBeVisible()
  for (const path of ['/orders', '/orders/12400104', '/requests', '/requests/1002', '/requests/new?order=12400104']) {
    await page.goto(path)
    await expect(page.locator('h1')).toBeVisible()
    await page.waitForTimeout(300)
    expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth), path).toBeLessThanOrEqual(0)
  }
})
