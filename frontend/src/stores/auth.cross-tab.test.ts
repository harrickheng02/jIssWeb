import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'

const channel = vi.hoisted(() => {
  const mock = { postMessage: vi.fn(), onmessage: (_event: MessageEvent) => {} }
  vi.stubGlobal('BroadcastChannel', class { constructor() { return mock } })
  return mock
})
import { useAuthStore } from './auth'

const latest = () => channel.postMessage.mock.calls.at(-1)![0]
const deliver = (data: unknown) => channel.onmessage(new MessageEvent('message', { data }))

beforeEach(() => {
  sessionStorage.clear()
  localStorage.clear()
  channel.postMessage.mockClear()
  setActivePinia(createPinia())
})

describe('多标签登录消息', () => {
  it('可接收同会话广播，但不接收退出前其他标签发出的迟到回复', () => {
    const auth = useAuthStore()
    auth.applyAuthSession('first')
    const previous = latest()
    deliver({ ...previous, value: 'updated' })
    expect(auth.token).toBe('updated')
    auth.clearAuth()
    deliver(previous)
    expect(auth.token).toBeNull()
    expect(sessionStorage.getItem('jissweb.session.token')).toBeNull()
  })

  it('迟到的退出消息不能清除新会话', () => {
    const auth = useAuthStore()
    auth.applyAuthSession('first')
    auth.clearAuth()
    const oldLogout = latest()
    auth.applyAuthSession('second')
    deliver(oldLogout)
    expect(auth.token).toBe('second')
  })

  it('恢复挂起的标签时不读取在别处退出过的旧凭据', () => {
    const auth = useAuthStore()
    auth.applyAuthSession('first')
    const snapshot = Object.fromEntries(Array.from({ length: sessionStorage.length }, (_, i) => {
      const key = sessionStorage.key(i)!
      return [key, sessionStorage.getItem(key)!]
    }))
    auth.clearAuth()
    for (const [key, value] of Object.entries(snapshot)) sessionStorage.setItem(key, value)
    setActivePinia(createPinia())
    expect(useAuthStore().token).toBeNull()
  })
})

it('存储事件先后顺序与广播消息不一致时以共享会话为准', () => {
  const auth = useAuthStore()
  auth.applyAuthSession('old')
  const key = 'jissweb.session.generation'
  const previous = localStorage.getItem(key)
  // BroadcastChannel and storage notifications may arrive in either order.
  deliver({ type: 'logout', generation: 'new' })
  localStorage.setItem(key, 'new')
  localStorage.removeItem('jissweb.session.hint')
  window.dispatchEvent(new StorageEvent('storage', { key, oldValue: previous, newValue: 'new' }))
  expect(auth.token).toBeNull()
  auth.applyAuthSession('current')
  window.dispatchEvent(new StorageEvent('storage', { key, oldValue: previous, newValue: 'new' }))
  expect(auth.token).toBe('current')
})
