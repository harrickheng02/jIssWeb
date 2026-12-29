import { sessionRequest } from '@/utils/sessionRequest'
import { defineStore } from 'pinia'
import { computed, onScopeDispose, ref } from 'vue'

const pendingEmailKey = 'jissweb.pending.email'
const pendingVerifyCooldownUntilKey = 'jissweb.pending.verify.cooldown.until'
const sessionTokenKey = 'jissweb.session.token'
// This shared marker contains no identity or credential. Same-account renewals preserve it.
export const generationKey = 'jissweb.session.generation'
const generation = () => localStorage.getItem(generationKey) ?? ''

// 非敏感标志：仅标记"曾经登录过"，供 main.ts 决定是否发起 restoreSession，避免未登录用户看到 401
const sessionHintKey = 'jissweb.session.hint'

// 清理 pre-BFF 时代遗留的旧 key
;['jissweb.jwt', 'jissweb.refresh.local'].forEach((k) => localStorage.removeItem(k))
;['jissweb.jwt', 'jissweb.refresh.session'].forEach((k) => sessionStorage.removeItem(k))

export type ForumRole = 'member' | 'moderator' | 'admin'

function decodeJwtPayload(token: string): Record<string, unknown> | null {
  const parts = token.split('.')
  if (parts.length < 2) return null
  const b64 = parts[1].replace(/-/g, '+').replace(/_/g, '/')
  const padded = b64 + '='.repeat((4 - (b64.length % 4)) % 4)
  try {
    const json = decodeURIComponent(
      atob(padded)
        .split('')
        .map((c) => `%${c.charCodeAt(0).toString(16).padStart(2, '0')}`)
        .join(''),
    )
    const obj = JSON.parse(json)
    return obj && typeof obj === 'object' ? (obj as Record<string, unknown>) : null
  } catch {
    return null
  }
}

type AuthChannelMsg = { generation: string } & (
  { type: 'token'; value: string } | { type: 'logout' } | { type: 'request-token' }
)

const authChannel = typeof BroadcastChannel !== 'undefined' ? new BroadcastChannel('jissweb.auth') : null

export const useAuthStore = defineStore('auth', () => {
  let finishSync: (() => void) | undefined
  let initialization: Promise<void> | undefined
  // A suspended tab may have missed the broadcast for a different login.
  let activeGeneration = generation()
  if ((sessionStorage.getItem(generationKey) ?? '') !== activeGeneration) {
    sessionStorage.removeItem(sessionTokenKey)
  }
  const token = ref<string | null>(sessionStorage.getItem(sessionTokenKey))
  const sessionVersion = ref(0)
  const isCurrentSession = (version: number) =>
    version === sessionVersion.value && activeGeneration === generation()

  function startGeneration() {
    activeGeneration = crypto.getRandomValues(new Uint32Array(4)).join('-')
    localStorage.setItem(generationKey, activeGeneration)
  }

  const changesSubject = (value: string) => !!token.value &&
    decodeJwtPayload(value)?.sub !== decodeJwtPayload(token.value)?.sub

  function setToken(value: string | null, newSession: boolean) {
    if (newSession || !value || !token.value || changesSubject(value)) sessionVersion.value++
    token.value = value
    if (value) {
      sessionStorage.setItem(generationKey, activeGeneration)
      sessionStorage.setItem(sessionTokenKey, value)
    } else {
      sessionStorage.removeItem(generationKey)
      sessionStorage.removeItem(sessionTokenKey)
    }
  }

  const pendingVerifyEmail = ref<string | null>(sessionStorage.getItem(pendingEmailKey))
  const pendingVerifyCooldownUntil = ref(Number(sessionStorage.getItem(pendingVerifyCooldownUntilKey) ?? '0'))

  // Browser storage and BroadcastChannel use separate event queues. If the broadcast
  // arrived first and was ignored, invalidate the old tab and ask for the new login.
  function syncGeneration() {
    if (activeGeneration === generation()) return
    activeGeneration = generation()
    setToken(null, true)
    authChannel?.postMessage({ type: 'request-token', generation: activeGeneration })
  }
  function onStorage(event: StorageEvent) {
    if (event.key === generationKey || event.key === null) syncGeneration()
  }
  window.addEventListener('storage', onStorage)
  onScopeDispose(() => window.removeEventListener('storage', onStorage))

  if (authChannel) {
    authChannel.onmessage = (event: MessageEvent<AuthChannelMsg>) => {
      const msg = event.data
      if (msg.generation !== generation()) return // delayed messages from a prior account
      if (msg.type === 'request-token') {
        if (token.value && activeGeneration === msg.generation) {
          authChannel.postMessage({ type: 'token', value: token.value, generation: activeGeneration })
        }
        return
      }
      const changed = activeGeneration !== msg.generation
      activeGeneration = msg.generation
      setToken(msg.type === 'token' ? msg.value : null, changed)
      finishSync?.()
    }
    if (!token.value) authChannel.postMessage({ type: 'request-token', generation: activeGeneration })
  }

  function applyAuthSession(accessToken: string, renewal = false) {
    // 静默换回其他身份时，正在关闭的页面和稍后恢复的本标签数据也要失效。
    const newSession = !renewal || changesSubject(accessToken)
    if (newSession) startGeneration()
    setToken(accessToken, newSession)
    localStorage.setItem(sessionHintKey, '1')
    authChannel?.postMessage({ type: 'token', value: accessToken, generation: activeGeneration })
  }

  function clearAuth() {
    // A newer account may already own the cookie before this tab sees its message.
    if (activeGeneration !== generation()) {
      syncGeneration()
      return false
    }
    startGeneration()
    setToken(null, true)
    localStorage.removeItem(sessionHintKey)
    authChannel?.postMessage({ type: 'logout', generation: activeGeneration })
    return true
  }

  // A deep link with only a cookie must wait for the initial identity. A cached
  // token still permits immediate navigation and a background renewal.
  async function initialize() {
    if (token.value) {
      void restoreSession()
      return
    }
    if (!localStorage.getItem(sessionHintKey)) return
    const version = sessionVersion.value
    if (authChannel) {
      await new Promise<void>(resolve => {
        finishSync = resolve
        setTimeout(resolve, 50)
      })
      finishSync = undefined
    }
    if (!token.value && isCurrentSession(version) && localStorage.getItem(sessionHintKey)) {
      await restoreSession()
    }
  }

  function initializeSession() {
    return initialization ??= initialize()
  }

  // 后台静默刷新：用 BFF HttpOnly Cookie 换新 access token
  // sessionStorage 已保障刷新后不丢登录态，此函数作为 token 更新手段
  function restoreSession() {
    const version = sessionVersion.value
    const previous = token.value
    const current = () => isCurrentSession(version) && previous === token.value
    return sessionRequest(async () => {
      if (!current()) return
      try {
        const res = await fetch('/api/bff/auth/token', {
          credentials: 'include',
          signal: AbortSignal.timeout(15000),
        })
        if (!res.ok) {
          if (res.status === 401 && current()) clearAuth()
          return
        }
        const body = (await res.json()) as { success: boolean; data?: { accessToken: string } }
        if (current() && body.success && body.data?.accessToken) {
          applyAuthSession(body.data.accessToken, true)
        }
      } catch {
        // 瞬时故障保留当前会话。只有当前请求的 401 可以清除登录态。
      }
    })
  }

  function setPendingVerifyEmail(value: string | null) {
    pendingVerifyEmail.value = value
    if (value) sessionStorage.setItem(pendingEmailKey, value)
    else {
      sessionStorage.removeItem(pendingEmailKey)
      setPendingVerifyCooldownUntil(0)
    }
  }

  function setPendingVerifyCooldownUntil(value: number) {
    pendingVerifyCooldownUntil.value = value
    if (value > 0) sessionStorage.setItem(pendingVerifyCooldownUntilKey, String(value))
    else sessionStorage.removeItem(pendingVerifyCooldownUntilKey)
  }

  function setPendingVerifyCooldown(seconds: number) {
    setPendingVerifyCooldownUntil(Date.now() + Math.max(seconds, 0) * 1000)
  }

  const sub = computed<string | null>(() => {
    const t = token.value?.trim()
    if (!t) return null
    const payload = decodeJwtPayload(t)
    const s = payload?.sub
    return typeof s === 'string' && s.length > 0 ? s : null
  })

  const forumRole = computed<ForumRole>(() => {
    const t = token.value?.trim()
    if (!t) return 'member'
    const payload = decodeJwtPayload(t)
    const raw = typeof payload?.forumRole === 'string' ? payload.forumRole.trim().toLowerCase() : ''
    if (raw === 'moderator' || raw === 'admin' || raw === 'member') return raw
    return 'member'
  })

  const canModerate = computed(() => forumRole.value === 'moderator' || forumRole.value === 'admin')
  const canAdmin = computed(() => forumRole.value === 'admin')

  const forumBoardIds = computed<string[]>(() => {
    const t = token.value?.trim()
    if (!t) return []
    const payload = decodeJwtPayload(t)
    const raw = payload?.forumBoardIds
    if (typeof raw !== 'string' || !raw.trim()) return []
    try {
      const parsed = JSON.parse(raw) as unknown
      if (!Array.isArray(parsed)) return []
      return parsed.filter((x): x is string => typeof x === 'string' && x.trim().length > 0).map((x) => x.trim())
    } catch {
      return []
    }
  })

  return {
    token,
    sessionVersion,
    isCurrentSession,
    pendingVerifyEmail,
    pendingVerifyCooldownUntil,
    sub,
    forumRole,
    canModerate,
    canAdmin,
    forumBoardIds,
    applyAuthSession,
    clearAuth,
    initializeSession,
    restoreSession,
    setPendingVerifyEmail,
    setPendingVerifyCooldownUntil,
    setPendingVerifyCooldown,
  }
})
