'use strict'

const providerNames = { codex: 'Codex', antigravity: 'Antigravity' }
const monthFormat = new Intl.DateTimeFormat('zh-CN', { year: 'numeric', month: 'long' })
const fullDate = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })
const eventDate = new Intl.DateTimeFormat('zh-CN', {
  month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
})
const clock = new Intl.DateTimeFormat('zh-CN', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
const number = new Intl.NumberFormat('zh-CN', { maximumFractionDigits: 1 })
const refreshButton = document.querySelector('#refresh')
const syncStatus = document.querySelector('#sync-status')
const upcoming = document.querySelector('#upcoming')
const selected = new Map()

let providers = Object.keys(providerNames).map(id => ({ id, busy: true, groups: [] }))
let month = firstOfMonth(new Date())
let currentDay = dayKey(new Date())
let requestInFlight = false
let connectionError = false
let pollTimer
let calendarTimer

function element(tag, className, text) {
  const node = document.createElement(tag)
  if (className) node.className = className
  if (text !== undefined) node.textContent = text
  return node
}

function dayKey(date) {
  return [date.getFullYear(), date.getMonth() + 1, date.getDate()].join('/')
}

function firstOfMonth(date) {
  return new Date(date.getFullYear(), date.getMonth(), 1, 12)
}

function readableCountdown(resetAt, now) {
  const difference = Date.parse(resetAt) - now
  if (difference <= 0) return '已到重置时间'
  const seconds = Math.ceil(difference / 1000)
  if (seconds < 60) return `${seconds} 秒后重置`
  const days = Math.floor(seconds / 86400)
  const hours = Math.floor(seconds / 3600) % 24
  const mins = Math.floor(seconds / 60) % 60
  if (days) return `${days} 天 ${hours} 小时后重置`
  if (hours) return `${hours} 小时 ${mins} 分后重置`
  return `${mins} 分 ${seconds % 60} 秒后重置`
}

function updateClocks() {
  const now = Date.now()
  for (const countdown of document.querySelectorAll('[data-countdown]')) {
    countdown.textContent = readableCountdown(countdown.dateTime, now)
  }
  const today = dayKey(new Date(now))
  if (today !== currentDay) {
    currentDay = today
    renderCalendar()
  }
}

function quotaValue(window) {
  if (window.disabled) return '已停用'
  if (window.remainingPercent !== null) {
    const value = window.remainingPercent
    return value > 0 && value < 0.1 ? '<0.1%' : `${number.format(value)}%`
  }
  if (window.remainingAmount !== null) return number.format(window.remainingAmount)
  return '—'
}

function isLow(window) {
  return !window.disabled && window.remainingPercent !== null && window.remainingPercent < 15
}

function ring(window, position) {
  const node = element('div', `gauge-ring ${position}${isLow(window) ? ' low' : ''}`)
  node.style.setProperty('--progress', `${window.remainingPercent}%`)
  return node
}

function renderGauge(windows) {
  const measurable = windows.filter(window => !window.disabled && window.remainingPercent !== null).slice(0, 2)
  const head = measurable[0] || windows.find(window => !window.disabled && window.remainingAmount !== null)
  const gauge = element('div', 'gauge')
  gauge.setAttribute('aria-hidden', 'true')
  gauge.append(ring(measurable[0] || { remainingPercent: 0, disabled: true }, 'outer'))
  if (measurable[1]) gauge.append(ring(measurable[1], 'inner'))
  gauge.append(
    element('div', 'gauge-number' + (head?.remainingPercent === null ? ' amount' : ''), head ? quotaValue(head) : '—'),
    element('div', 'gauge-caption', head ? `${head.label}剩余` : '当前无百分比'),
  )
  return gauge
}

function renderQuotaList(windows) {
  const list = element('ul', 'quota-list')
  for (const window of windows) {
    const caution = isLow(window) ? ' low' : ''
    const row = element('li', 'quota-row' + caution)
    const showReset = window.resetAt && !window.disabled
    const time = showReset ? element('time', 'quota-time') : element('span', 'quota-time', '暂无重置时间')
    if (showReset) {
      time.dateTime = window.resetAt
      time.dataset.countdown = ''
      time.title = fullDate.format(new Date(window.resetAt))
    }
    row.append(element('span', 'quota-name', window.label), element('strong', 'quota-value' + caution, quotaValue(window)), time)
    list.append(row)
  }
  return list
}

function renderProvider(provider) {
  const card = document.getElementById(provider.id)
  const content = card.querySelector('.provider-content')
  const select = card.querySelector('.group-select')
  const group = provider.groups.find(group => group.id === selected.get(provider.id)) || provider.groups[0]
  select.hidden = provider.groups.length < 2
  const optionsMatch = [...select.options].every((option, index) =>
    option.value === provider.groups[index]?.id && option.textContent === provider.groups[index]?.name)
  if (select.options.length !== provider.groups.length || !optionsMatch) {
    select.replaceChildren(...provider.groups.map(item => new Option(item.name, item.id)))
  }
  if (group) select.value = group.id

  if (!group) {
    const placeholder = element('div', 'provider-placeholder')
    const status = provider.busy ? '正在读取额度' : '额度暂不可用'
    placeholder.append(element('strong', '', status))
    if (!provider.busy) placeholder.append(element('p', '', provider.error?.message || 'CLI 未返回可显示的额度。'))
    content.replaceChildren(placeholder)
    return
  }

  const windows = [...group.windows].sort((a, b) => Number(a.weekly) - Number(b.weekly))
  const layout = element('div', 'quota-layout')
  layout.append(renderGauge(windows), renderQuotaList(windows))
  content.replaceChildren(layout)
  if (provider.error) {
    const checked = fullDate.format(new Date(provider.updatedAt))
    content.append(element('p', 'provider-note warning', `刷新失败 · 显示 ${checked} 的读数。 ${provider.error.message}`))
  }
}

function calendarEvents() {
  return providers.flatMap(provider => provider.groups.flatMap(group => group.windows
    .filter(window => window.weekly && !window.disabled && window.resetAt)
    .map(window => ({
      provider: provider.id,
      group: group.name,
      stale: connectionError || Boolean(provider.error),
      date: new Date(window.resetAt),
    })))).sort((a, b) => a.date - b.date)
}

function eventLabel(event) {
  const provider = providerNames[event.provider]
  const group = event.group && event.group !== provider ? ` · ${event.group}` : ''
  return `${provider}${group} ${fullDate.format(event.date)}${event.stale ? '（上次读数）' : ''}`
}

function renderUpcoming(events) {
  const future = events.filter(event => event.date.getTime() > Date.now())
  const items = future.map(event => {
    const item = element('li', 'event')
    const name = element('span')
    name.append(element('i', `dot ${event.provider}`), document.createTextNode(providerNames[event.provider]))
    const time = element('time', '', eventDate.format(event.date))
    time.dateTime = event.date.toISOString()
    time.title = eventLabel(event)
    item.append(name, time)
    const detail = [event.group !== providerNames[event.provider] ? event.group : '', event.stale ? '上次读数' : '']
      .filter(Boolean).join(' · ')
    if (detail) item.append(element('span', 'event-group', detail))
    return item
  })
  upcoming.replaceChildren(...(items.length ? items : [element('li', 'event-empty', '暂无已知的周额度重置时间')]))
  clearTimeout(calendarTimer)
  if (future[0]) calendarTimer = setTimeout(() => renderUpcoming(calendarEvents()),
    Math.min(future[0].date.getTime() - Date.now() + 100, 2_147_000_000))
}

function renderCalendar() {
  const events = calendarEvents()
  const byDate = new Map()
  for (const event of events) {
    const key = dayKey(event.date)
    if (!byDate.has(key)) byDate.set(key, [])
    byDate.get(key).push(event)
  }

  document.querySelector('#month-label').textContent = monthFormat.format(month)
  const start = new Date(month)
  const offset = (start.getDay() + 6) % 7
  start.setDate(1 - offset)
  const length = new Date(month.getFullYear(), month.getMonth() + 1, 0).getDate()
  const cells = Array.from({ length: Math.ceil((length + offset) / 7) * 7 }, (_, index) => {
    const date = new Date(start)
    date.setDate(start.getDate() + index)
    const key = dayKey(date)
    const eventsToday = byDate.get(key) || []
    const cell = element('div', 'day')
    if (date.getMonth() !== month.getMonth()) cell.classList.add('outside')
    if (key === currentDay) {
      cell.classList.add('current')
      cell.setAttribute('aria-current', 'date')
    }
    const label = element('time', '', String(date.getDate()))
    label.dateTime = `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
    const dots = element('span', 'day-dots')
    dots.setAttribute('aria-hidden', 'true')
    if (eventsToday.length) {
      cell.classList.add('has-event')
      cell.title = eventsToday.map(eventLabel).join('\n')
      label.setAttribute('aria-label', cell.title)
      for (const provider of new Set(eventsToday.map(event => event.provider))) dots.append(element('i', `dot ${provider}`))
    }
    cell.append(label, dots)
    return cell
  })
  document.querySelector('#days').replaceChildren(...cells)
  renderUpcoming(events)
}

function updateStatus() {
  const busy = requestInFlight || providers.some(provider => provider.busy)
  refreshButton.disabled = busy
  const times = providers.map(provider => Date.parse(provider.updatedAt)).filter(Number.isFinite)
  const errors = providers.filter(provider => provider.error).length
  if (connectionError) syncStatus.textContent = '本地服务未连接'
  else if (busy) syncStatus.textContent = '正在读取额度'
  else if (errors && times.length) syncStatus.textContent = '部分读数未更新'
  else if (errors) syncStatus.textContent = '额度暂不可用'
  else if (times.length) syncStatus.textContent = `更新于 ${clock.format(Math.max(...times))}`
  else syncStatus.textContent = '等待读取'
}

async function update(force = false) {
  if (requestInFlight) return
  clearTimeout(pollTimer)
  requestInFlight = true
  if (force) updateStatus()
  try {
    const response = await fetch(force ? '/api/refresh' : '/api/quotas', {
      method: force ? 'POST' : 'GET',
      signal: AbortSignal.timeout(6000),
    })
    if (!response.ok) throw new Error('Local request failed')
    const next = (await response.json()).providers
    const recovered = connectionError
    connectionError = false
    if (recovered || JSON.stringify(next) !== JSON.stringify(providers)) {
      providers = next
      providers.forEach(renderProvider)
      renderCalendar()
      updateClocks()
    }
  } catch {
    connectionError = true
    providers = providers.map(provider => ({ ...provider, busy: false }))
    providers.forEach(renderCurrentProvider)
    renderCalendar()
    updateClocks()
  } finally {
    requestInFlight = false
    updateStatus()
    pollTimer = setTimeout(update, providers.some(provider => provider.busy) ? 750 : 15_000)
  }
}

function renderCurrentProvider(provider) {
  const error = provider.error ?? (connectionError
    ? { message: '请确认 Start.cmd 的窗口正在运行，然后点击刷新。' }
    : null)
  renderProvider({ ...provider, error })
}

for (const provider of providers) {
  document.getElementById(provider.id).querySelector('select').addEventListener('change', event => {
    selected.set(provider.id, event.target.value)
    const active = providers.find(item => item.id === provider.id)
    renderCurrentProvider(active)
    updateClocks()
  })
}

document.querySelector('#previous').addEventListener('click', () => {
  month.setMonth(month.getMonth() - 1)
  renderCalendar()
})
document.querySelector('#next').addEventListener('click', () => {
  month.setMonth(month.getMonth() + 1)
  renderCalendar()
})
document.querySelector('#today').addEventListener('click', () => {
  month = firstOfMonth(new Date())
  renderCalendar()
})
refreshButton.addEventListener('click', () => update(true))
document.addEventListener('visibilitychange', () => {
  if (!document.hidden) update()
})

providers.forEach(renderProvider)
renderCalendar()
setInterval(updateClocks, 1000)
update()
