import { afterEach, expect, it, vi } from 'vitest'
import { createApp, nextTick, ref } from 'vue'
import { createPinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import ElementPlus from 'element-plus'
import HeaderUserMenu from './HeaderUserMenu.vue'

const isLoggedIn = ref(false)
vi.mock('@/composables/useCurrentUser', () => ({
  useCurrentUser: () => ({ isLoggedIn, nickname: ref('测试用户'), canModerate: ref(true) }),
}))
vi.mock('@/composables/logout', () => ({ logout: vi.fn() }))

let dispose: () => void
afterEach(() => dispose())

async function mountMenu(loggedIn: boolean) {
  isLoggedIn.value = loggedIn
  const root = document.createElement('div')
  document.body.appendChild(root)
  const router = createRouter({
    history: createMemoryHistory(),
    routes: ['/', '/auth', '/me', '/me/points', '/skills'].map(path => ({ path, component: { render: () => null } })),
  })
  const app = createApp(HeaderUserMenu).use(createPinia()).use(router).use(ElementPlus)
  app.mount(root)
  dispose = () => { app.unmount(); root.remove() }
  await router.isReady()
  return { router, trigger: root.querySelector<HTMLElement>('.avatar-trigger')! }
}

it('访客头像使用有名称的原生按钮，激活后进入认证页', async () => {
  const { trigger, router } = await mountMenu(false)
  expect(trigger).toBeInstanceOf(HTMLButtonElement)
  expect(trigger.getAttribute('aria-label')).toBe('登录 / 注册')
  trigger.click()
  await vi.waitFor(() => expect(router.currentRoute.value.path).toBe('/auth'))
})

it('显式打开的账号菜单不会因移出头像而收起，Escape 和外部点击可以关闭', async () => {
  const { trigger } = await mountMenu(true)
  expect(trigger).toBeInstanceOf(HTMLButtonElement)
  expect(trigger.getAttribute('aria-label')).toBe('账号菜单')
  trigger.click()
  await nextTick()
  const first = document.querySelector<HTMLElement>('.user-pop a')!
  expect(first.textContent).toContain('个人中心')
  expect(first.closest('[role="dialog"]')?.getAttribute('aria-label')).toBe('账号菜单')
  expect(trigger.getAttribute('aria-haspopup')).toBe('dialog')
  trigger.dispatchEvent(new MouseEvent('mouseleave'))
  await new Promise(resolve => setTimeout(resolve, 250))
  expect(trigger.getAttribute('aria-expanded')).toBe('true')
  first.focus()
  first.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }))
  await nextTick()
  expect(trigger.getAttribute('aria-expanded')).toBe('false')
  expect(document.activeElement).toBe(trigger)
  trigger.click()
  await nextTick()
  expect(trigger.getAttribute('aria-expanded')).toBe('true')
  document.body.click()
  await nextTick()
  expect(trigger.getAttribute('aria-expanded')).toBe('false')
})

it.each([
  ['侦探积分', '/me/points'],
  ['技能商店', '/skills'],
])('账号菜单提供%s，选中后收起菜单', async (label, path) => {
  const { trigger, router } = await mountMenu(true)
  trigger.click()
  await nextTick()
  const menu = document.querySelector('.user-pop')!
  const link = menu.querySelector<HTMLAnchorElement>('a[href="' + path + '"]')
  expect(link?.textContent).toContain(label)
  expect(menu.textContent).not.toContain('即将推出')
  link!.click()
  await vi.waitFor(() => expect(router.currentRoute.value.path).toBe(path))
  expect(trigger.getAttribute('aria-expanded')).toBe('false')
})
