import { afterEach, expect, test, vi } from 'vitest'
import { startSession } from './session'

afterEach(() => vi.unstubAllGlobals())

test('refuses a profile mismatch', async () => {
  const fetch = vi.fn()
    .mockResolvedValueOnce(Response.json({ token: 'synthetic', expiresIn: 30 }))
    .mockResolvedValueOnce(Response.json({ owner: 'B' }))
    .mockResolvedValueOnce(Response.json({ signedOut: true }))
  vi.stubGlobal('fetch', fetch)
  await expect(startSession('A')).rejects.toThrow('Owner unavailable')
  expect(fetch).toHaveBeenLastCalledWith('/api/local/session', expect.objectContaining({ method: 'DELETE' }))
})

test('sign-out revokes the active session with its own bearer', async () => {
  const fetch = vi.fn()
    .mockResolvedValueOnce(Response.json({ token: 'synthetic', expiresIn: 30 }))
    .mockResolvedValueOnce(Response.json({ owner: 'A' }))
    .mockResolvedValueOnce(Response.json({ signedOut: true }))
  vi.stubGlobal('fetch', fetch)
  const session = await startSession('A')
  await session.close()
  expect(fetch).toHaveBeenLastCalledWith('/api/local/session', expect.objectContaining({
    method: 'DELETE', headers: { Authorization: 'Bearer synthetic' },
  }))
})
