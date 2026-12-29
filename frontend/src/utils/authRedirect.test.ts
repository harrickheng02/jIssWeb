import { afterEach, describe, expect, it, vi } from 'vitest'
import { redirectToLogin } from './authRedirect'

const nav = vi.hoisted(() => ({ currentRoute: { value: { name: '' } }, push: vi.fn() }))
vi.mock('@/router', () => ({ default: nav }))

afterEach(() => vi.clearAllMocks())

describe('续期失败后的登录入口', () => {
  it.each(['auth', 'arena-weekly'])('已在 %s 时就地恢复访客入口，不丢失当前地址', async name => {
    nav.currentRoute.value.name = name
    await redirectToLogin()
    expect(nav.push).not.toHaveBeenCalled()
  })

  it('在个人页面仍前往登录', async () => {
    nav.currentRoute.value.name = 'me-seasons'
    await redirectToLogin()
    expect(nav.push).toHaveBeenCalledExactlyOnceWith({ name: 'auth' })
  })
})
