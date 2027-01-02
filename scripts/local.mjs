import { spawnSync } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { existsSync } from 'node:fs'
import { createServer } from 'node:net'
import { setTimeout as delay } from 'node:timers/promises'

const command = process.argv[2]
const base = 'http://127.0.0.1:4400'
const env = { ...process.env, RF_PROCESSOR_KEY: randomBytes(32).toString('hex') }
const accounts = []
for (const name of ['receipts_host', 'processor_host', 'business', 'jobs']) {
  const account = 'rf' + name.replace('_', '')
  const key = randomBytes(64).toString('base64')
  accounts.push(account + ':' + key)
  const endpoints = ['Blob', 'Queue', 'Table'].map((service, index) =>
    service + 'Endpoint=http://storage:' + (10000 + index) + '/' + account)
  env['RF_' + name.toUpperCase()] = [
    'DefaultEndpointsProtocol=http', 'AccountName=' + account, 'AccountKey=' + key, ...endpoints
  ].join(';')
}
env.RF_STORAGE_ACCOUNTS = accounts.join(';')

function compose(...args) {
  const result = spawnSync('docker', ['compose', '-p', 'receiptflow-local', '-f', 'compose.yaml', ...args],
    { stdio: 'inherit', env })
  if (result.status !== 0) process.exit(result.status ?? 1)
}

async function ready() {
  for (let attempt = 0; attempt < 60; attempt++) {
    try {
      const res = await fetch(base + '/api/local/ready', { signal: AbortSignal.timeout(3500) })
      if (res.ok && (await res.json()).ready) {
        console.log('ReceiptFlow ready at ' + base)
        return
      }
    } catch {
      // Wait for both Functions hosts to finish cold start.
    }
    await delay(1500)
  }
  throw new Error('Local startup timed out. Inspect receiptflow-local container logs.')
}

if (command === 'up') {
  for (const path of ['web/dist/index.html', 'artifacts/Receipts/host.json', 'artifacts/Processor/host.json']) {
    if (!existsSync(path)) throw new Error('Missing ' + path + '. Follow the README build steps.')
  }
  await new Promise((resolve, reject) => {
    const server = createServer().on('error', reject)
    server.listen(4400, '127.0.0.1', () => server.close(resolve))
  })
  compose('up', '-d', '--pull', 'never')
  await ready()
} else if (command === 'down') {
  compose('down')
} else if (command === 'pull') {
  compose('pull', 'storage', 'web', 'processor', 'receipts')
  const build = spawnSync('docker', ['build', '-t', 'receiptflow-validator:local', 'parser'], { stdio: 'inherit' })
  if (build.status !== 0) process.exit(build.status ?? 1)
} else if (command === 'check') {
  await ready()
} else {
  throw new Error('Use node scripts/local.mjs up | down | pull | check')
}
