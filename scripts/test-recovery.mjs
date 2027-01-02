import { execFileSync, spawnSync } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { setTimeout as delay } from 'node:timers/promises'

// Use disposable storage so advancing the test clock cannot expire demo data.
const image = readFileSync('compose.yaml', 'utf8').match(/image: (mcr.microsoft.com\/azure-storage\/azurite@sha256:[a-f0-9]{64})/)[1]
const key = randomBytes(64).toString('base64')
const env = { ...process.env, AZURITE_ACCOUNTS: 'rftest:' + key }
const docker = (...args) => execFileSync('docker', args, { env, encoding: 'utf8' }).trim()
const id = docker('run', '--rm', '-d', '-e', 'AZURITE_ACCOUNTS',
  '-p', '127.0.0.1::10000', '-p', '127.0.0.1::10001', '-p', '127.0.0.1::10002',
  image, 'azurite', '--silent', '--disableTelemetry', '--skipApiVersionCheck',
  '--blobHost', '0.0.0.0', '--queueHost', '0.0.0.0', '--tableHost', '0.0.0.0')
try {
  const endpoints = ['Blob', 'Queue', 'Table'].map((service, i) =>
    service + 'Endpoint=http://' + docker('port', id, String(10000 + i)) + '/rftest')
  const store = ['DefaultEndpointsProtocol=http', 'AccountName=rftest', 'AccountKey=' + key, ...endpoints].join(';')
  for (let attempt = 0; attempt < 60; attempt++) {
    try {
      await fetch(endpoints[0].split('=')[1], { signal: AbortSignal.timeout(1000) })
      break
    } catch { await delay(500) }
  }
  const test = spawnSync('dotnet', ['test', 'services/Receipts.Tests', '-c', 'Release'], {
    stdio: 'inherit', env: { ...process.env, RF_TEST_STORAGE: store },
  })
  process.exitCode = test.status ?? 1
} finally {
  docker('stop', id)
}
