import { mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs'
import { createServer } from 'node:http'
import { homedir } from 'node:os'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { defaultLanguage, isLanguage, localizeGroups, quotaError } from './localization.mjs'
import { openOnWindows, readAntigravity, readCodex } from './providers.mjs'

const root = fileURLToPath(new URL('.', import.meta.url))
const interval = 3 * 60_000
const retryInterval = 30_000
const manualInterval = 5_000
const host = '127.0.0.1'
const port = Number(process.env.AGENT_QUOTA_PORT ?? 47865)
const appId = 'agent-quota-local-v1'
const apiVersion = 2
const managedByTray = process.argv.includes('--tray')
const settingsDir = process.env.AGENT_QUOTA_SETTINGS_DIR
  || join(process.env.LOCALAPPDATA || join(homedir(), 'AppData', 'Local'), 'AgentQuota')
const languagePath = join(settingsDir, 'language.txt')
let language = readLanguage()

const files = new Map([
  ['/', ['index.html', 'text/html; charset=utf-8']],
  ['/style.css', ['style.css', 'text/css; charset=utf-8']],
  ['/dashboard.js', ['dashboard.js', 'text/javascript; charset=utf-8']],
  ['/web-language.js', ['web-language.js', 'text/javascript; charset=utf-8']],
].map(([route, [file, type]]) => [route, { type, body: readFileSync(new URL(file, import.meta.url)) }]))

const providers = [
  { id: 'codex', read: readCodex },
  { id: 'antigravity', read: readAntigravity },
].map(provider => ({
  ...provider, groups: [], updatedAt: null, attemptedAt: 0, task: null, error: null,
}))

function readLanguage() {
  try {
    const value = readFileSync(languagePath, 'utf8').trim()
    return isLanguage(value) ? value : defaultLanguage
  } catch {
    return defaultLanguage
  }
}

function saveLanguage(value) {
  mkdirSync(settingsDir, { recursive: true })
  const temporary = `${languagePath}.${process.pid}.tmp`
  try {
    writeFileSync(temporary, value + '\n', 'utf8')
    renameSync(temporary, languagePath)
    language = value
  } finally {
    if (language !== value) rmSync(temporary, { force: true })
  }
}

function refresh(force) {
  const now = Date.now()
  for (const provider of providers) {
    const wait = force ? manualInterval : provider.error ? retryInterval : interval
    if (provider.task || now - provider.attemptedAt < wait) continue
    provider.attemptedAt = now
    provider.task = provider.read(root).then(groups => {
      provider.groups = groups
      provider.updatedAt = new Date().toISOString()
      provider.error = null
    }, error => {
      provider.error = typeof error.code === 'string' && /^[a-z-]+$/.test(error.code) ? error.code : 'read-failed'
    }).finally(() => { provider.task = null })
  }
}

function write(response, status, type, body) {
  response.writeHead(status, {
    'Content-Type': type,
    'Cache-Control': 'no-store',
    'Content-Security-Policy': "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'",
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'no-referrer',
  }).end(body)
}

function json(response, status, body) {
  write(response, status, 'application/json; charset=utf-8', JSON.stringify(body))
}

function snapshot() {
  return {
    language,
    intervalMs: interval,
    providers: providers.map(({ id, groups, updatedAt, task, error }) => ({
      id, groups: localizeGroups(groups, language), updatedAt, busy: task !== null,
      error: error ? quotaError(id, error, language) : null,
    })),
  }
}

function changeLanguage(request, response) {
  let body = ''
  request.setEncoding('utf8')
  request.on('data', chunk => {
    if (body.length <= 16) body = (body + chunk).slice(0, 17)
  })
  request.on('end', () => {
    if (!isLanguage(body)) {
      json(response, 400, { error: 'Unsupported language' })
      return
    }
    try {
      if (body !== language) saveLanguage(body)
      json(response, 200, snapshot())
    } catch {
      json(response, 500, { error: 'Could not save language' })
    }
  })
}

const server = createServer((request, response) => {
  const address = server.address()
  const hosts = [`${host}:${address.port}`, `localhost:${address.port}`]
  if (!hosts.includes(request.headers.host) || request.headers['sec-fetch-site'] === 'cross-site') {
    json(response, 403, { error: 'Local requests only' })
    return
  }

  const route = (request.url || '').split('?', 1)[0]
  const origin = request.headers.origin
  if (route.startsWith('/api/') && origin && origin !== `http://${request.headers.host}`) {
    json(response, 403, { error: 'Local requests only' })
    return
  }
  if (route === '/api/health' && request.method === 'GET') {
    json(response, 200, { app: appId, apiVersion })
    return
  }
  if (route === '/api/language' && request.method === 'POST') {
    changeLanguage(request, response)
    return
  }
  if (route === '/api/quotas' && request.method === 'GET'
    || route === '/api/refresh' && request.method === 'POST') {
    refresh(request.method === 'POST')
    json(response, 200, snapshot())
    return
  }
  if (route === '/favicon.ico' && request.method === 'GET') {
    response.writeHead(204).end()
    return
  }
  const file = files.get(route)
  if (file && request.method === 'GET') {
    write(response, 200, file.type, file.body)
    return
  }
  json(response, 404, { error: 'Not found' })
})

function publish(url) {
  if (managedByTray) {
    console.log(`AGENT_QUOTA_URL=${url}`)
    return
  }
  console.log(`Agent Quota: ${url}`)
  console.log('Keep this window open. Press Ctrl+C to stop.')
  if (process.platform === 'win32' && process.argv.includes('--open')) openOnWindows(url)
}

server.on('listening', () => {
  if (managedByTray) {
    process.stdin.once('end', () => server.close())
    process.stdin.resume()
  }
  publish(`http://${host}:${server.address().port}`)
})
server.on('error', async error => {
  if (error.code !== 'EADDRINUSE') {
    console.error(error.message)
    process.exitCode = 1
    return
  }
  const url = `http://${host}:${port}`
  try {
    const result = await fetch(url + '/api/health', { signal: AbortSignal.timeout(1000) })
    const peer = result.ok ? await result.json() : null
    if (peer?.app === appId && peer.apiVersion === apiVersion) {
      if (managedByTray) publish(url)
      else {
        console.log(`Agent Quota is already running: ${url}`)
        if (process.platform === 'win32' && process.argv.includes('--open')) openOnWindows(url)
      }
      return
    }
  } catch {
    // The default port belongs to another application.
  }
  server.listen(0, host)
})

if (!Number.isInteger(port) || port < 0 || port > 65535) {
  console.error('AGENT_QUOTA_PORT must be an integer from 0 to 65535.')
  process.exitCode = 1
} else {
  server.listen(port, host)
}
