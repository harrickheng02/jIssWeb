import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useAuthStore } from './auth'

function makeFetchOk(body: unknown) {
  return vi.fn().mockResolvedValue({
    ok: true,
    status: 200,
    json: () => Promise.resolve(body),
  })
}

function makeFetchStatus(status: number) {
  return vi.fn().mockResolvedValue({
    ok: false,
    status,
    json: () => Promise.resolve({ success: false }),
  })
}

beforeEach(() => {
  setActivePinia(createPinia())
  sessionStorage.clear()
  localStorage.clear()
})

afterEach(() => {
  vi.restoreAllMocks()
})

describe('applyAuthSession / clearAuth', () => {
  it('applyAuthSession 写入 token 和 sessionStorage', () => {
    const auth = useAuthStore()
    auth.applyAuthSession('my-token')
    expect(auth.token).toBe('my-token')
    expect(sessionStorage.getItem('jissweb.session.token')).toBe('my-token')
  })

  it('clearAuth 清空 token 和 sessionStorage', () => {
    const auth = useAuthStore()
    auth.applyAuthSession('my-token')
    auth.clearAuth()
    expect(auth.token).toBeNull()
    expect(sessionStorage.getItem('jissweb.session.token')).toBeNull()
  })

  it('页面刷新后从 sessionStorage 恢复 token（同步）', () => {
    sessionStorage.setItem('jissweb.session.token', 'persisted-token')
    const auth = useAuthStore()
    expect(auth.token).toBe('persisted-token')
  })

  it('不向 localStorage 写 token', () => {
    const auth = useAuthStore()
    auth.applyAuthSession('my-token')
    expect(localStorage.getItem('jissweb.jwt')).toBeNull()
    expect(localStorage.getItem('jissweb.refresh.local')).toBeNull()
  })

  it('applyAuthSession 写入 sessionHint', () => {
    const auth = useAuthStore()
    auth.applyAuthSession('my-token')
    expect(localStorage.getItem('jissweb.session.hint')).toBe('1')
  })

  it('clearAuth 清除 sessionHint', () => {
    const auth = useAuthStore()
    auth.applyAuthSession('my-token')
    expect(localStorage.getItem('jissweb.session.hint')).toBe('1')
    auth.clearAuth()
    expect(localStorage.getItem('jissweb.session.hint')).toBeNull()
  })

  it('401 restoreSession 同时清除 sessionHint', async () => {
    sessionStorage.setItem('jissweb.session.token', 'stale')
    localStorage.setItem('jissweb.session.hint', '1')
    vi.stubGlobal('fetch', makeFetchStatus(401))
    const auth = useAuthStore()
    await auth.restoreSession()
    expect(localStorage.getItem('jissweb.session.hint')).toBeNull()
  })
})

describe('restoreSession', () => {
  it('成功时更新 token 和 sessionStorage', async () => {
    vi.stubGlobal('fetch', makeFetchOk({ success: true, data: { accessToken: 'new-token' } }))
    const auth = useAuthStore()
    await auth.restoreSession()
    expect(auth.token).toBe('new-token')
    expect(sessionStorage.getItem('jissweb.session.token')).toBe('new-token')
  })

  it('401 时清空 token（cookie 已失效）', async () => {
    sessionStorage.setItem('jissweb.session.token', 'stale-token')
    vi.stubGlobal('fetch', makeFetchStatus(401))
    const auth = useAuthStore()
    await auth.restoreSession()
    expect(auth.token).toBeNull()
    expect(sessionStorage.getItem('jissweb.session.token')).toBeNull()
  })

  it('网络错误时保留 sessionStorage 中的 token', async () => {
    sessionStorage.setItem('jissweb.session.token', 'cached-token')
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Network error')))
    const auth = useAuthStore()
    // token 从 sessionStorage 初始化
    expect(auth.token).toBe('cached-token')
    await auth.restoreSession()
    // 网络错误不清 token
    expect(auth.token).toBe('cached-token')
  })

  it('502 时保留 token（BFF 瞬时故障）', async () => {
    sessionStorage.setItem('jissweb.session.token', 'cached-token')
    vi.stubGlobal('fetch', makeFetchStatus(502))
    const auth = useAuthStore()
    await auth.restoreSession()
    expect(auth.token).toBe('cached-token')
  })
})

describe('会话交替', () => {
  it('同一账号续期保留会话标记，静默恢复其他账号时所有旧标记失效', async () => {
    const auth = useAuthStore()
    const token = (sub: string) => 'x.' + btoa(JSON.stringify({ sub })) + '.sig'
    const key = 'jissweb.session.generation'
    auth.applyAuthSession(token('first'))
    const version = auth.sessionVersion
    const original = sessionStorage.getItem(key)
    auth.applyAuthSession(token('first') + '2', true)
    expect(auth.isCurrentSession(version)).toBe(true)
    expect(sessionStorage.getItem(key)).toBe(original)
    vi.stubGlobal('fetch', makeFetchOk({ success: true, data: { accessToken: token('second') } }))
    await auth.restoreSession()
    expect(auth.sub).toBe('second')
    expect(auth.isCurrentSession(version)).toBe(false)
    expect(sessionStorage.getItem(key)).not.toBe(original)
    expect(localStorage.getItem(key)).toBe(sessionStorage.getItem(key))
  })

  it('退出后不接受仍在途的静默恢复结果', async () => {
    const auth = useAuthStore()
    auth.applyAuthSession('old')
    vi.stubGlobal('fetch', makeFetchOk({ success: true, data: { accessToken: 'late' } }))
    const pending = auth.restoreSession()
    auth.clearAuth()
    await pending
    expect(auth.token).toBeNull()
    expect(localStorage.getItem('jissweb.session.hint')).toBeNull()
    expect(sessionStorage.getItem('jissweb.session.token')).toBeNull()
  })

  it('旧恢复请求的 401 不得清除随后登录的账户', async () => {
    const auth = useAuthStore()
    vi.stubGlobal('fetch', makeFetchStatus(401))
    const pending = auth.restoreSession()
    auth.applyAuthSession('current')
    await pending
    expect(auth.token).toBe('current')
    expect(localStorage.getItem('jissweb.session.hint')).toBe('1')
  })
})

describe('首次导航', () => {
  it('无登录提示的访客不发起静默恢复', async () => {
    const request = makeFetchStatus(401)
    vi.stubGlobal('fetch', request)
    await useAuthStore().initializeSession()
    expect(request).not.toHaveBeenCalled()
  })

  it('关闭所有标签后直接访问受限页，应用启动和路由等待同一次恢复', async () => {
    localStorage.setItem('jissweb.session.hint', '1')
    const request = makeFetchOk({ success: true, data: { accessToken: 'restored' } })
    vi.stubGlobal('fetch', request)
    const auth = useAuthStore()
    await Promise.all([auth.initializeSession(), auth.initializeSession()])
    expect(auth.token).toBe('restored')
    expect(request).toHaveBeenCalledTimes(1)
  })

  it('有本标签缓存时不让慢速静默请求阻塞首次导航', async () => {
    sessionStorage.setItem('jissweb.session.token', 'cached')
    const request = makeFetchStatus(502)
    vi.stubGlobal('fetch', request)
    const auth = useAuthStore()
    await auth.initializeSession()
    expect(auth.token).toBe('cached')
    await vi.waitFor(() => expect(request).toHaveBeenCalledTimes(1))
  })
})
