import { expect, test } from '@playwright/test'

test('isolates owner sessions and enforces the processor boundary', async ({ request }) => {
  const local = '/api/local/'
  const auth = async (name: string) => {
    const res = await request.post(local + 'session/' + name, { headers: { 'X-ReceiptFlow-Local': '1' } })
    expect(res.status()).toBe(200)
    expect(res.headers()['cache-control']).toContain('no-store')
    expect(res.headers()['x-request-id']).toMatch(/^[a-f0-9]{32}$/i)
    return { Authorization: 'Bearer ' + (await res.json()).token }
  }
  expect((await request.get(local + 'ready')).status()).toBe(200)
  expect((await request.get(local + 'workspace')).status()).toBe(401)
  expect((await request.get(local + 'workspace', { headers: { Authorization: 'Bearer invalid' } })).status()).toBe(401)
  expect((await request.post(local + 'session/A')).status()).toBe(403)
  expect((await request.post(local + 'session/A', {
    headers: { Origin: 'https://example.invalid', 'X-ReceiptFlow-Local': '1' },
  })).status()).toBe(403)
  expect((await request.post(local + 'session/worker', { headers: { 'X-ReceiptFlow-Local': '1' } })).status()).toBe(400)
  const a = await auth('A')
  const b = await auth('B')
  expect((await request.get(local + 'internal/ready', { headers: a })).status()).toBe(403)
  expect(await (await request.get(local + 'workspace?owner=B', { headers: a })).json()).toEqual({ owner: 'A' })
  expect((await request.delete(local + 'session', { headers: a })).status()).toBe(200)
  expect((await request.get(local + 'workspace', { headers: a })).status()).toBe(401)
  expect(await (await request.get(local + 'workspace', { headers: b })).json()).toEqual({ owner: 'B' })
  await request.delete(local + 'session', { headers: b })
})

test('clears the active workspace when the session expires', async ({ page }) => {
  await page.clock.install()
  await page.goto('/')
  await page.getByRole('button', { name: 'Owner A' }).click()
  await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible()
  await page.clock.fastForward(30 * 60 * 1000)
  await expect(page.getByText('Session ended. Choose a profile to sign in again.')).toBeVisible()
  await expect(page.getByRole('navigation')).toHaveCount(0)
})

for (const width of [320, 390, 768, 1440, 1920]) {
  test('workspace navigation and identity change at ' + width, async ({ page }) => {
    const external: string[] = []
    page.on('request', req => {
      if (new URL(req.url()).origin !== 'http://127.0.0.1:4400') external.push(new URL(req.url()).origin)
    })
    await page.setViewportSize({ width, height: 844 })
    await page.goto('/')
    await page.getByRole('button', { name: 'Owner A' }).click()
    await expect(page.getByRole('heading', { name: 'Overview' })).toBeFocused()
    await page.getByRole('button', { name: 'View receipts' }).click()
    await expect(page.getByText('No receipts yet')).toBeVisible()
    for (const name of ['Reports', 'Category rules']) {
      await page.getByRole('button', { name }).press('Enter')
      await expect(page.getByRole('heading', { name, exact: true })).toBeFocused()
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await page.getByRole('button', { name: 'Sign out' }).click()
    await page.getByRole('button', { name: 'Owner B' }).click()
    await expect(page.getByText('Owner B', { exact: true })).toBeVisible()
    await expect(page.getByText('Owner A')).toHaveCount(0)
    await expect(page.getByRole('heading', { name: 'Overview' })).toBeVisible()
    expect(await page.evaluate(() => localStorage.length + sessionStorage.length)).toBe(0)
    await page.reload()
    await expect(page.getByRole('heading', { name: 'Choose a workspace' })).toBeVisible()
    expect(external).toEqual([])
  })
}
