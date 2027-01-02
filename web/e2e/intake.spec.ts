import { expect, test, type APIRequestContext } from '@playwright/test'
import { randomBytes } from 'node:crypto'
import { crc32 } from 'node:zlib'
import { execFileSync } from 'node:child_process'

const receipts = '/api/v1/receipts'
const processor = 'receiptflow-local-processor-1'
const base = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=', 'base64')

// An independent synthetic PNG with a unique, length-controlled ancillary chunk.
function sample(size = 256) {
  const chunk = Buffer.alloc(size - base.length)
  chunk.writeUInt32BE(chunk.length - 12)
  chunk.write('rfLo', 4)
  randomBytes(16).copy(chunk, 8)
  chunk.writeUInt32BE(crc32(chunk.subarray(4, -4)), chunk.length - 4)
  return Buffer.concat([base.subarray(0, -12), chunk, base.subarray(-12)])
}

async function client(request: APIRequestContext, owner: string) {
  const session = await request.post('/api/local/session/' + owner, { headers: { 'X-ReceiptFlow-Local': '1' } })
  const headers = { Authorization: 'Bearer ' + (await session.json()).token }
  return {
    send: (data: Buffer, type = 'image/png') =>
      request.post(receipts, { headers: { ...headers, 'Content-Type': type }, data }),
    get: (path: string) => request.get(path, { headers }),
    search: (data: object = {}) => request.post(receipts + '/search', { headers, data }),
    remove: (path: string, tag?: string) => request.delete(path, {
      headers: tag ? { ...headers, 'If-Match': tag } : headers,
    }),
    async clean(path: string) {
      for (let i = 0; i < 4; i++) {
        const current = await this.get(path)
        if (current.status() === 404) return
        if ((await this.remove(path, current.headers().etag)).status() === 204) return
      }
      throw new Error('Synthetic receipt cleanup failed')
    },
  }
}

test('rejects invalid input and validates exact size boundaries through a single owner job', async ({ request }) => {
  test.setTimeout(120000)
  const a = await client(request, 'A')
  const b = await client(request, 'B')
  const paths = new Set<string>()
  let independent = ''
  try {
    expect((await request.post(receipts, { data: base })).status()).toBe(401)
    expect((await a.send(Buffer.alloc(0))).status()).toBe(400)
    expect((await a.send(base, 'text/plain')).status()).toBe(415)
    expect((await a.send(base, 'application/pdf')).status()).toBe(422)
    expect((await a.send(sample(4000001))).status()).toBe(413)
    expect((await a.search({ owner: 'B' })).status()).toBe(400)
    expect((await a.search({ from: '2027-02-30' })).status()).toBe(400)
    const bytes = sample(4000000)
    const uploads = await Promise.all([a.send(bytes), a.send(bytes)])
    for (const response of uploads) if (response.headers().location) paths.add(response.headers().location)
    expect(uploads.map(r => r.status()).sort()).toEqual([200, 202])
    expect(paths.size).toBe(1)
    const path = uploads[0].headers().location
    const other = await b.send(bytes)
    independent = other.headers().location
    expect(other.status()).toBe(202)
    expect(independent).not.toBe(path)
    expect((await b.get(path)).status()).toBe(404)
    expect((await b.remove(path, '*')).status()).toBe(404)
    expect((await a.get(path + '/source')).status()).toBe(404)
    expect((await a.remove(path)).status()).toBe(428)
    expect((await a.remove(path, '"staleView00000000"')).status()).toBe(412)
    const small = await a.send(sample(3999999))
    paths.add(small.headers().location)
    const truncated = await a.send(sample().subarray(0, 60))
    paths.add(truncated.headers().location)
    for (const [who, url, code] of [[a, path, 'validated'], [b, independent, 'validated'],
      [a, small.headers().location, 'validated'], [a, truncated.headers().location, 'corrupt']] as const) {
      await expect.poll(async () => (await (await who.get(url)).json()).job.code, { timeout: 45000 }).toBe(code)
      const detail = await (await who.get(url)).json()
      expect(detail.job.attempts).toBe(1)
      expect(detail.posting).toBeUndefined()
      expect(detail.sourceStatus).toBe(code === 'validated' ? 'available' : 'rejected')
    }
    const first = await (await a.search({ limit: 1 })).json()
    expect(first.count).toBeGreaterThanOrEqual(3)
    const cursor = first.nextCursor
    expect((await b.search({ limit: 1, cursor })).status()).toBe(409)
    const next = await (await a.search({ limit: 1, cursor })).json()
    expect(next.items[0].tracking.receiptId).not.toBe(first.items[0].tracking.receiptId)
    expect((await (await a.search({ from: '2027-01-01' })).json()).count).toBe(0)
    expect((await (await a.search({ state: 'failed', includeUndated: true })).json()).count).toBeGreaterThan(0)
    await a.clean(path)
    expect((await a.get(path)).status()).toBe(404)
    expect((await a.search({ limit: 1, cursor })).status()).toBe(409)
    const fresh = await a.send(bytes)
    paths.add(fresh.headers().location)
    expect(fresh.status()).toBe(202)
    expect(fresh.headers().location).not.toBe(path)
  } finally {
    for (const path of paths) if (path) await a.clean(path)
    if (independent) await b.clean(independent)
  }
})

test('tracks one upload through a paused processor, refresh, offline state and deletion', async ({ page, request }) => {
  test.setTimeout(120000)
  const a = await client(request, 'A')
  const button = (name: string) => page.getByRole('button', { name, exact: true })
  const bytes = sample()
  await page.setViewportSize({ width: 360, height: 800 })
  await page.goto('/')
  await button('Owner A').click()
  await button('Add receipt').click()
  const picker = page.locator('input[type=file]')
  const select = (name: string) => picker.setInputFiles({ name, mimeType: 'image/png', buffer: bytes })
  await select('first.png')
  await button('Clear').click()
  await expect(button('Upload receipt')).toBeDisabled()
  await select('second.png')
  await select('final.png')
  await expect(page.getByText('final.png')).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  let path = ''
  let paused = false
  try {
    execFileSync('docker', ['pause', processor])
    paused = true
    const response = page.waitForResponse(r => r.url().endsWith(receipts) && r.status() === 202)
    await button('Upload receipt').click()
    path = (await response).headers().location
    const id = path.split('/').at(-1)!
    const row = page.locator('.line').filter({ hasText: id })
    await expect(row).toContainText('Queued')
    const original = await a.get(path)
    expect((await original.json()).sourceStatus).toBe('quarantined')
    await page.reload()
    await button('Owner A').click()
    await button('Receipts').click()
    await expect(row).toContainText('Not yet known')
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await page.context().setOffline(true)
    await expect(page.getByText(/Disconnected/)).toBeVisible()
    await expect(row).toContainText('Queued')
    execFileSync('docker', ['unpause', processor])
    paused = false
    await page.context().setOffline(false)
    await expect(row).toContainText('File validated', { timeout: 45000 })
    expect((await a.remove(path, original.headers().etag)).status()).toBe(412)
    await row.getByRole('button').click()
    await button('Delete receipt').click()
    await button('Cancel').click()
    await expect(row).toBeVisible()
    await row.getByRole('button').click()
    await button('Delete receipt').click()
    await button('Delete permanently').click()
    await expect(row).toHaveCount(0)
    expect((await a.get(path)).status()).toBe(404)
  } finally {
    if (paused) execFileSync('docker', ['unpause', processor])
    if (path) await a.clean(path)
  }
})
