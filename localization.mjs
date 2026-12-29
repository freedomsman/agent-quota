export const defaultLanguage = 'en'

export function isLanguage(value) {
  return value === 'en' || value === 'zh-CN'
}

const messages = {
  en: {
    codex: {
      'missing-cli': 'Codex CLI was not found. Install Codex, then refresh.',
      login: 'Run codex login and sign in with your ChatGPT account.',
      'no-quota': 'Codex did not report subscription quota. Check your ChatGPT sign-in.',
      timeout: 'The Codex quota request timed out. Try refreshing.',
    },
    antigravity: {
      'missing-cli': 'Antigravity CLI (agy) was not found. Install it and sign in with Google.',
      login: 'Run agy login and sign in with your Google account.',
      'no-quota': 'Antigravity did not report personal quota. Check agy usage --json.',
      timeout: 'The Antigravity quota request timed out. Try refreshing.',
      version: 'Run agy update to enable quota queries, then refresh.',
      format: 'Antigravity returned an unreadable response. Check agy usage --json.',
    },
    'custom-cli': 'The configured CLI path is unavailable.',
    'read-failed': 'Could not read quota. Check your connection and CLI sign-in, then refresh.',
  },
  'zh-CN': {
    codex: {
      'missing-cli': '找不到 Codex CLI。请安装 Codex 后刷新。',
      login: '请运行 codex login，并使用 ChatGPT 账号登录。',
      'no-quota': 'Codex 未返回订阅额度。请检查 ChatGPT 登录状态。',
      timeout: 'Codex 额度读取超时，请稍后刷新。',
    },
    antigravity: {
      'missing-cli': '找不到 Antigravity CLI（agy）。请安装并使用 Google 账号登录。',
      login: '请运行 agy login，并使用 Google 账号登录。',
      'no-quota': 'Antigravity 未返回个人额度。请检查 agy usage --json。',
      timeout: 'Antigravity 额度读取超时，请稍后刷新。',
      version: '请运行 agy update 更新额度查询功能，然后刷新。',
      format: 'Antigravity 返回的数据无法读取。请检查 agy usage --json。',
    },
    'custom-cli': '指定的 CLI 路径不可用。',
    'read-failed': '额度读取失败。请检查网络与 CLI 登录状态后刷新。',
  },
}

export function quotaError(provider, code, language) {
  const copy = messages[language]
  return { code, message: copy[provider]?.[code] || copy[code] || copy['read-failed'] }
}

function windowLabel({ minutes, title }, language) {
  const chinese = language === 'zh-CN'
  if (!Number.isFinite(minutes) || minutes <= 0) return title || (chinese ? '额度' : 'Quota')
  if (minutes % 1440 === 0) {
    const days = minutes / 1440
    return chinese ? `${days} 天` : `${days} ${days === 1 ? 'day' : 'days'}`
  }
  if (minutes % 60 === 0) {
    const hours = minutes / 60
    return chinese ? `${hours} 小时` : `${hours} ${hours === 1 ? 'hour' : 'hours'}`
  }
  return chinese ? `${minutes} 分钟` : `${minutes} min`
}

export function localizeGroups(groups, language) {
  return groups.map((group, index) => ({
    id: group.id,
    name: group.name || (language === 'zh-CN' ? `模型组 ${index + 1}` : `Model group ${index + 1}`),
    windows: group.windows.map(({ title, ...window }) => ({
      ...window,
      label: windowLabel({ minutes: window.minutes, title }, language),
    })),
  }))
}
