import { spawn, execFile } from 'node:child_process'
import { existsSync } from 'node:fs'
import { homedir } from 'node:os'
import { delimiter, join, dirname, isAbsolute } from 'node:path'
import { createInterface } from 'node:readline'
import { promisify } from 'node:util'

const run = promisify(execFile)
const timeout = 20_000
const maxOutput = 2 * 1024 * 1024

class QuotaError extends Error {
  constructor(code) {
    super(code)
    this.code = code
  }
}

async function packagedCodex() {
  // A running process can retain the previous version's WindowsApps path after a Store update.
  const powershell = join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'WindowsPowerShell', 'v1.0', 'powershell.exe')
  try {
    const { stdout } = await run(powershell, [
      '-NoProfile', '-NonInteractive', '-Command',
      "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; Get-AppxPackage -Name 'OpenAI.Codex' -ErrorAction Stop | Select-Object -ExpandProperty InstallLocation",
    ], { timeout: 8000, windowsHide: true })
    for (const location of stdout.split(/\r?\n/).map(line => line.trim())) {
      if (!isAbsolute(location)) continue
      const file = join(location, 'app', 'resources', 'codex.exe')
      if (existsSync(file)) return { file, args: [] }
    }
  } catch {
    // The desktop package may be unavailable to this Windows user.
  }
  return null
}

async function executable(tool) {
  const windows = process.platform === 'win32'
  const override = process.env[tool === 'codex' ? 'AGENT_QUOTA_CODEX' : 'AGENT_QUOTA_AGY']
  if (override) {
    if (!isAbsolute(override) || !existsSync(override)) throw new QuotaError('custom-cli')
    return { file: override, args: [] }
  }

  const appData = process.env.LOCALAPPDATA || join(homedir(), 'AppData', 'Local')
  const dirs = (process.env.PATH || '').split(delimiter).map(dir => dir.replace(/^"|"$/g, '')).filter(isAbsolute)
  const conventional = tool === 'agy'
    ? [join(appData, 'agy', 'bin'), join(homedir(), '.local', 'bin')]
    : [join(process.env.APPDATA || join(homedir(), 'AppData', 'Roaming'), 'npm')]
  for (const dir of [...dirs, ...conventional]) {
    const binary = join(dir, tool + (windows ? '.exe' : ''))
    if (existsSync(binary)) return { file: binary, args: [] }
    if (windows && tool === 'codex' && existsSync(join(dir, 'codex.cmd'))) {
      // The npm shim wraps this entry point. Run it directly without a shell.
      const script = join(dir, 'node_modules', '@openai', 'codex', 'bin', 'codex.js')
      if (existsSync(script)) return { file: process.execPath, args: [script] }
    }
  }
  if (windows && tool === 'codex') {
    const command = await packagedCodex()
    if (command) return command
  }
  throw new QuotaError('missing-cli')
}

function validDate(value) {
  const time = typeof value === 'number' ? value : typeof value === 'string' ? Date.parse(value) : NaN
  return Number.isFinite(time) && time > 0 && time <= 8.64e15 ? new Date(time).toISOString() : null
}

function percent(value) {
  return Number.isFinite(value) ? Math.min(100, Math.max(0, value)) : null
}

export function parseCodex(result) {
  const snapshots = Object.values(result?.rateLimitsByLimitId ?? {}).filter(Boolean)
  if (!snapshots.length && result?.rateLimits) snapshots.push(result.rateLimits)
  return snapshots.map((snapshot, index) => ({
    id: snapshot.limitId ?? `codex-${index}`,
    name: snapshot.limitName || (snapshot.limitId === 'codex' || !snapshot.limitId ? 'Codex' : snapshot.limitId),
    windows: ['primary', 'secondary'].filter(key => snapshot[key] != null).map(key => {
      const value = snapshot[key]
      const used = percent(value.usedPercent)
      const minutes = value.windowDurationMins
      return {
        id: key,
        minutes,
        weekly: minutes === 10080,
        remainingPercent: used === null ? null : 100 - used,
        remainingAmount: null,
        resetAt: validDate(Number.isFinite(value.resetsAt) ? value.resetsAt * 1000 : null),
        disabled: false,
      }
    }),
  })).filter(group => group.windows.length)
}

export function parseAntigravity(envelope) {
  const groups = envelope?.command?.data?.groups ?? envelope?.groups
  if (!Array.isArray(groups)) return []
  return groups.map((group, index) => ({
    id: `group-${index}`,
    name: group.name,
    windows: (Array.isArray(group.buckets) ? group.buckets : []).map((bucket, bucketIndex) => {
      const period = String(bucket.window || '').trim()
      const periodKey = period.toLowerCase().replace(/[\s_-]/g, '')
      const bucketId = String(bucket.id || '')
      const weekly = ['weekly', 'week', '7d', '7days', '168h', '10080m', '10080min'].includes(periodKey)
        || /(?:^|[-_])weekly$/i.test(bucketId)
      const fiveHour = ['5h', '5hr', '5hours', '300m', '300min'].includes(periodKey) || /(?:^|[-_])5h$/i.test(bucketId)
      return {
        id: bucket.id || `bucket-${bucketIndex}`,
        minutes: weekly ? 10080 : fiveHour ? 300 : null,
        title: period || bucket.name,
        weekly,
        remainingPercent: Number.isFinite(bucket.remaining_fraction) ? percent(bucket.remaining_fraction * 100) : null,
        remainingAmount: Number.isFinite(bucket.remaining_amount) && bucket.remaining_amount >= 0 ? bucket.remaining_amount : null,
        resetAt: validDate(bucket.reset_time),
        disabled: bucket.disabled === true,
      }
    }),
  })).filter(group => group.windows.length)
}

function cliFailure(tool, details) {
  if (/api[- ]?key|personal quota.*(?:not available|unavailable)|no quota summary/i.test(details)) {
    return new QuotaError('no-quota')
  }
  if (/authenticat|sign.?in|not logged|log.?in|unauthori[sz]ed|\b401\b/i.test(details)) {
    return new QuotaError('login')
  }
  if (tool === 'agy' && /unknown (?:command|flag)|unrecognized|unsupported flag/i.test(details)) {
    return new QuotaError('version')
  }
  return new QuotaError('read-failed')
}

async function readCodexRpc(cwd) {
  const command = await executable('codex')
  return new Promise((resolve, reject) => {
    const child = spawn(command.file, [...command.args, 'app-server'], {
      cwd, windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'],
    })
    const output = createInterface({ input: child.stdout })
    let stderr = ''
    let settled = false
    const deadline = setTimeout(() => finish(new QuotaError('timeout')), timeout)

    function finish(error, result) {
      if (settled) return
      settled = true
      clearTimeout(deadline)
      output.close()
      child.stdin.destroy()
      child.kill()
      if (error) reject(error)
      else resolve(result)
    }

    const send = message => child.stdin.write(JSON.stringify(message) + '\n')
    child.stderr.on('data', chunk => { stderr = (stderr + chunk).slice(-4096) })
    child.stdin.on('error', () => finish(cliFailure('codex', stderr)))
    child.once('error', error => finish(error.code === 'ENOENT'
      ? new QuotaError('missing-cli')
      : cliFailure('codex', stderr)))
    child.once('close', () => finish(cliFailure('codex', stderr)))

    output.on('line', line => {
      let message
      try {
        message = JSON.parse(line)
      } catch {
        return
      }
      if (message?.id !== 1 && message?.id !== 2) return
      if (message.error) {
        finish(cliFailure('codex', String(message.error.message ?? '')))
      } else if (message.id === 1) {
        send({ method: 'initialized', params: {} })
        send({ id: 2, method: 'account/rateLimits/read' })
      } else {
        finish(null, message.result)
      }
    })
    send({ id: 1, method: 'initialize', params: { clientInfo: { name: 'agent_quota', version: '1.0.0' } } })
  })
}

export async function readCodex(cwd) {
  const groups = parseCodex(await readCodexRpc(cwd))
  if (groups.length) return groups
  throw new QuotaError('no-quota')
}

export async function readAntigravity(cwd) {
  const command = await executable('agy')
  let stdout
  try {
    ({ stdout } = await run(command.file, [...command.args, 'usage', '--json'], {
      cwd, timeout, maxBuffer: maxOutput, windowsHide: true,
    }))
  } catch (error) {
    if (error.killed) throw new QuotaError('timeout')
    throw cliFailure('agy', String(error.stdout ?? '') + String(error.stderr ?? ''))
  }
  let envelope
  try {
    envelope = JSON.parse(stdout.trim())
  } catch {
    throw new QuotaError('format')
  }
  if (envelope?.status === 'ERROR') throw cliFailure('agy', String(envelope.error ?? ''))
  const groups = parseAntigravity(envelope)
  if (groups.length) return groups
  throw new QuotaError('no-quota')
}

export function openOnWindows(url) {
  const file = join(process.env.SystemRoot || 'C:\\Windows', 'explorer.exe')
  const child = spawn(file, [url], { cwd: dirname(file), detached: true, stdio: 'ignore' })
  child.on('error', () => {})
  child.unref()
}
