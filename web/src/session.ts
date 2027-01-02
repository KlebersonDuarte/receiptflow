export type Owner = 'A' | 'B'
export type Session = Awaited<ReturnType<typeof startSession>>
export class SessionEnded extends Error {}

export async function startSession(alias: Owner) {
  const response = await fetch('/api/local/session/' + alias, {
    method: 'POST',
    headers: { 'X-ReceiptFlow-Local': '1' },
    cache: 'no-store',
  })
  if (!response.ok) throw new Error('Sign-in failed')
  const { token, expiresIn } = await response.json()
  if (typeof token !== 'string' || !token || !(expiresIn > 0)) throw new Error('Invalid session')
  const headers = { Authorization: 'Bearer ' + token }
  const session = {
    expiresAt: Date.now() + expiresIn * 1000,
    async verify() {
      const result = await fetch('/api/local/workspace', { headers, cache: 'no-store' })
      if (!result.ok || (await result.json()).owner !== alias) throw new SessionEnded('Owner unavailable')
      return alias
    },
    async receipts(path = '', init: RequestInit = {}) {
      return fetch('/api/v1/receipts' + path, {
        ...init, cache: 'no-store', redirect: 'error', signal: AbortSignal.timeout(15000),
        headers: { ...init.headers, ...headers },
      })
    },
    async close() {
      await fetch('/api/local/session', { method: 'DELETE', headers, keepalive: true })
    },
  }
  try {
    await session.verify()
  } catch (error) {
    await session.close().catch(() => {})
    throw error
  }
  return session
}
