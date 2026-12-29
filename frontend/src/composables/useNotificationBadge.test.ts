import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createApp, nextTick } from 'vue'
import { getForumUnreadNotificationCount, getMe } from '@/api/clients'
import { useAuthStore } from '@/stores/auth'
import { useNotificationBadge } from './useNotificationBadge'

vi.mock('@/api/clients', () => ({
  getForumUnreadNotificationCount: vi.fn(),
  getMe: vi.fn(),
}))

function token(sub: string, suffix = '') {
  return 'header.' + btoa(JSON.stringify({ sub })) + '.sig' + suffix
}

function summary(unreadCount: number) {
  return { success: true, data: { profile: null, forum: { unreadCount } } }
}

let unmount: () => void
function mountBadge() {
  let badge!: ReturnType<typeof useNotificationBadge>
  const app = createApp({
    setup() {
      badge = useNotificationBadge()
      return () => null
    },
  })
  app.mount(document.createElement('div'))
  unmount = () => app.unmount()
  return badge
}

beforeEach(() => {
  vi.resetAllMocks()
  sessionStorage.clear()
  setActivePinia(createPinia())
  useAuthStore().applyAuthSession(token('a'))
  vi.mocked(getMe).mockResolvedValueOnce(summary(7))
})

afterEach(() => unmount())

describe('页头未读徽标归属', () => {
  it('换账号立即清空并采用新摘要，同账号续期不重复请求', async () => {
    const auth = useAuthStore()
    vi.mocked(getMe).mockResolvedValueOnce(summary(2))
    const badge = mountBadge()
    await vi.waitFor(() => expect(badge.unreadCount.value).toBe(7))
    auth.applyAuthSession(token('b'))
    expect(badge.unreadCount.value).toBe(0)
    await vi.waitFor(() => expect(badge.unreadCount.value).toBe(2))
    auth.applyAuthSession(token('b', 'renewed'), true)
    await nextTick()
    expect(badge.unreadCount.value).toBe(2)
    expect(getMe).toHaveBeenCalledTimes(2)
    expect(getForumUnreadNotificationCount).not.toHaveBeenCalled()
  })

  it('标记已读后旧轮询响应不能恢复旧数字，异常返回也不清空未读', async () => {
    const badge = mountBadge()
    await vi.waitFor(() => expect(badge.unreadCount.value).toBe(7))
    let resolveOld!: () => void
    vi.mocked(getForumUnreadNotificationCount)
      .mockImplementationOnce(() => new Promise(resolve => {
        resolveOld = () => resolve({ success: true, data: { count: 7 } })
      }))
      .mockResolvedValueOnce({ success: true, data: { count: 3 } })
      .mockResolvedValueOnce({ success: false })
    badge.refresh()
    window.dispatchEvent(new CustomEvent('jiss-forum-notifications-changed'))
    await nextTick()
    expect(badge.unreadCount.value).toBe(3)
    resolveOld()
    await nextTick()
    expect(badge.unreadCount.value).toBe(3)
    badge.refresh()
    await nextTick()
    expect(badge.unreadCount.value).toBe(3)
  })

  it('更晚返回的初始摘要不能覆盖已读操作后的实时计数', async () => {
    let finish!: () => void
    vi.mocked(getMe).mockReset().mockImplementationOnce(() => new Promise(resolve => {
      finish = () => resolve(summary(11))
    }))
    const badge = mountBadge()
    vi.mocked(getForumUnreadNotificationCount).mockResolvedValueOnce({ success: true, data: { count: 0 } })
    badge.refresh()
    await nextTick()
    finish()
    await nextTick()
    await nextTick()
    expect(badge.unreadCount.value).toBe(0)
  })

  it.each(['退出', '换账号'])('%s后旧账号的刷新结果不能还原未读数', async action => {
    const auth = useAuthStore()
    const badge = mountBadge()
    await vi.waitFor(() => expect(badge.unreadCount.value).toBe(7))
    let release!: () => void
    vi.mocked(getForumUnreadNotificationCount).mockImplementationOnce(
      () => new Promise(resolve => { release = () => resolve({ success: true, data: { count: 13 } }) }),
    )
    badge.refresh()
    if (action === '退出') auth.clearAuth()
    else {
      vi.mocked(getMe).mockResolvedValueOnce(summary(0))
      auth.applyAuthSession(token('b'))
    }
    await nextTick()
    release()
    await nextTick()
    expect(badge.unreadCount.value).toBe(0)
  })
})
