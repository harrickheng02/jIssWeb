import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import { getMe } from '@/api/clients'
import { useCurrentUser } from './useCurrentUser'
import { nextTick } from 'vue'

vi.mock('@/api/clients', () => ({ getMe: vi.fn() }))

function token(sub: string, suffix = '') {
  return 'header.' + btoa(JSON.stringify({ sub })) + '.sig' + suffix
}
function summary(nickname: string, unreadCount: number) {
  return { success: true, data: { profile: { nickname }, forum: { unreadCount } } }
}

beforeEach(() => {
  vi.resetAllMocks()
  sessionStorage.clear()
  setActivePinia(createPinia())
})

describe('个人摘要归属', () => {
  it('同一账户只发一次，同身份轮换保留资料，换账户清空并重新加载', async () => {
    const auth = useAuthStore()
    const load = vi.mocked(getMe).mockResolvedValueOnce(summary('用户一', 7)).mockResolvedValueOnce(summary('用户二', 0))
    auth.applyAuthSession(token('one'))
    const me = useCurrentUser()
    const other = useCurrentUser()
    await vi.waitFor(() => expect(me.nickname.value).toBe('用户一'))
    auth.applyAuthSession(token('one', '2'))
    await nextTick()
    expect(load).toHaveBeenCalledTimes(1)
    auth.applyAuthSession(token('two'))
    expect(other.nickname.value).toBeNull()
    await vi.waitFor(() => expect(other.nickname.value).toBe('用户二'))
    expect(me.forumUnreadCount.value).toBe(0)
    expect(load).toHaveBeenCalledTimes(2)
  })

  it('不让上一账号缓慢的个人摘要覆盖当前用户', async () => {
    let release!: (value: ReturnType<typeof summary>) => void
    const load = vi.mocked(getMe)
      .mockImplementationOnce(() => new Promise(resolve => { release = resolve }))
      .mockResolvedValueOnce(summary('当前用户', 2))
    const auth = useAuthStore()
    auth.applyAuthSession(token('old'))
    const me = useCurrentUser()
    auth.clearAuth()
    auth.applyAuthSession(token('current'))
    await nextTick()
    expect(load).toHaveBeenCalledTimes(2)
    release(summary('前一用户', 7))
    await nextTick()
    expect(me.nickname.value).toBe('当前用户')
    expect(me.forumUnreadCount.value).toBe(2)
  })
})
