import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createPinia, disposePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import axios from 'axios'
import { ElMessage } from 'element-plus'
import App from '@/App.vue'
import { useAuthStore } from '@/stores/auth'
import { markAllForumNotificationsRead } from '@/api/clients'
import NotificationsView from './NotificationsView.vue'
import MeSettingsView from './me/MeSettingsView.vue'

// 保留两个实际入口、App 的身份监听和通知页的离开守卫。
vi.mock('@/components/layout/AppHeader.vue', () => import('@/components/layout/HeaderUserMenu.vue'))
vi.mock('@/components/layout/AppFooter.vue', () => ({ default: () => null }))
vi.mock('@/components/legal/LegalDialogs.vue', () => ({ default: () => null }))
vi.mock('element-plus', () => ({ ElMessage: { success: vi.fn(), warning: vi.fn() } }))
vi.mock('@/api/clients', async importOriginal => ({
  ...await importOriginal<typeof import('@/api/clients')>(),
  getMe: async () => ({ success: false }),
  listForumNotifications: async () => ({ success: true, data: { items: [], totalCount: 0 } }),
  markAllForumNotificationsRead: vi.fn(async () => ({ success: true })),
}))

function token(sub: string, suffix = '') {
  return 'header.' + btoa(JSON.stringify({ sub })) + '.sig' + suffix
}

let teardown: () => void
afterEach(() => {
  teardown()
  vi.restoreAllMocks()
  vi.clearAllMocks()
})

async function mountPage(path: string) {
  sessionStorage.clear()
  localStorage.clear()
  const root = document.createElement('div')
  const app = createApp(App)
  const pinia = createPinia()
  app.use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('a'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: { render: () => null } },
      { path: '/notifications', component: NotificationsView, meta: { requiresAuth: true } },
      { path: '/me', redirect: '/me/settings' },
      { path: '/me/settings', component: MeSettingsView, meta: { requiresAuth: true } },
    ],
  })
  await router.push(path)
  app.use(router)
  app.directive('loading', () => {})
  for (const name of ['el-avatar', 'el-divider', 'el-switch', 'el-icon', 'el-skeleton']) {
    app.component(name, () => null)
  }
  for (const name of ['el-card', 'el-popover', 'el-button']) {
    app.component(name, (_, { slots }) => h(name === 'el-button' ? 'button' : 'div', slots.default?.()))
  }
  app.mount(root)
  teardown = () => {
    app.unmount()
    disposePinia(pinia)
  }
  await nextTick()
  return { auth, router, root }
}

describe('浏览器退出入口与受限页面', () => {
  it.each([
    ['头像菜单', '/notifications', '.user-pop button'],
    ['个人设置', '/me/settings', '.me-section button'],
  ])('%s 退出未得到确认时只提示本地退出，离开受限页', async (_, path, selector) => {
    const { auth, router, root } = await mountPage(path)
    const post = vi.spyOn(axios, 'post').mockRejectedValue(new Error('offline'))
    const button = root.querySelector<HTMLButtonElement>(selector)
    expect(button?.textContent).toContain('退出登录')
    button!.click()
    expect(auth.token).toBeNull()
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('home'))
    expect(post).toHaveBeenCalledExactlyOnceWith('/api/bff/auth/revoke', {}, expect.anything())
    expect(ElMessage.warning).toHaveBeenCalledExactlyOnceWith('已退出本地账号，未能确认服务端会话已撤销')
    expect(ElMessage.success).not.toHaveBeenCalled()
    expect(markAllForumNotificationsRead).not.toHaveBeenCalled()
  })

  it('通知页切换到另一账号时不把新账号的消息全部标为已读', async () => {
    const { auth, router } = await mountPage('/notifications')
    auth.applyAuthSession(token('b'))
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('home'))
    expect(markAllForumNotificationsRead).not.toHaveBeenCalled()
  })

  it('同账号续期后正常离开仍尝试标为已读，服务失败不阻断导航', async () => {
    const { auth, router } = await mountPage('/notifications')
    vi.mocked(markAllForumNotificationsRead).mockRejectedValueOnce(new Error('offline'))
    auth.applyAuthSession(token('a', 'renewed'), true)
    await router.push('/')
    expect(markAllForumNotificationsRead).toHaveBeenCalledTimes(1)
    expect(router.currentRoute.value.name).toBe('home')
  })
})
