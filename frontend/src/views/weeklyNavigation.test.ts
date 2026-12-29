import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import ElementPlus, { ElMessage } from 'element-plus'
import router from '@/router'
import AuthView from './AuthView.vue'
import ArenaProfileView from './ArenaProfileView.vue'
import ArenaHallOfTuringView from './ArenaHallOfTuringView.vue'

const { login, hall, profile } = vi.hoisted(() => ({ login: vi.fn(), hall: vi.fn(), profile: vi.fn() }))
vi.mock('@/api/clients', () => ({
  bffLogin: login,
  getRegistrationStatus: async () => ({ success: true, data: { enabled: true, remainingToday: 3 } }),
  getArenaProfile: profile,
  getArenaAiqiTrend: async () => ({ success: true, data: [] }),
  getHallOfTuring: async () => hall() ?? { success: true, data: { items: [] } },
}))
vi.mock('vue-turnstile', () => ({ default: () => null }))

const stub = { render: () => null }
const from = '?from=arena-weekly&week=2026-04-06&page=3'
const root = document.createElement('div')
let teardown: (() => void) | undefined
afterEach(() => {
  teardown?.()
  teardown = undefined
  vi.restoreAllMocks()
  vi.resetAllMocks()
  vi.unstubAllEnvs()
})

async function mount(url: string) {
  vi.stubEnv('VITE_TURNSTILE_SITE_KEY', '')
  const history = createMemoryHistory()
  const nav = createRouter({
    history,
    routes: [
      { path: '/', name: 'home', component: stub },
      { path: '/auth', name: 'auth', component: AuthView },
      { path: '/auth/forgot', component: stub },
      { path: '/arena/hall-of-turing', component: ArenaHallOfTuringView },
      { path: '/arena/profile/:personaId', name: 'arena-profile', component: ArenaProfileView, props: true },
      { path: '/arena/weekly', name: 'arena-weekly', component: stub },
    ],
  })
  const pinia = createPinia()
  const app = createApp({ render: () => h(RouterView) }).use(pinia).use(ElementPlus)
  await nav.push(url)
  app.use(nav)
  document.body.appendChild(root)
  app.mount(root)
  teardown = () => { app.unmount(); root.remove(); disposePinia(pinia) }
  await nextTick()
  return nav
}

async function submit(query: string) {
  vi.spyOn(ElMessage, 'success').mockReturnValue({ close: vi.fn() })
  const nav = await mount('/auth' + query)
  vi.spyOn(nav, 'replace')
  const panel = root.querySelector('#pane-login')!
  for (const input of panel.querySelectorAll<HTMLInputElement>('input[type=email], input[type=password]')) {
    input.value = input.type === 'email' ? 'member@example.test' : 'Example123'
    input.dispatchEvent(new Event('input', { bubbles: true }))
  }
  await nextTick()
  panel.querySelector<HTMLButtonElement>('button.auth-page__submit')!.click()
  expect(login).toHaveBeenCalledOnce()
  return nav
}

const success = { success: true, data: { accessToken: 'test' } }

describe('周报入口', () => {
  it('应用路由允许访客打开指定周', () => {
    const route = router.resolve('/arena/weekly?week=2026-04-06')
    expect(route.name).toBe('arena-weekly')
    expect(route.meta.requiresAuth).toBeFalsy()
    expect(route.meta.requiresModerate).toBeFalsy()
    expect(route.meta.requiresAdmin).toBeFalsy()
  })

  it('名人堂在没有档案时也能进入周报', async () => {
    await mount('/arena/hall-of-turing')
    expect(root.querySelector('a[href="/arena/weekly"]')?.textContent).toContain('图灵场周报')
  })

  it.each([true, false])('名人堂不渲染揭露者姓名、代号或人数，仍能进档案，旧响应 %s', async legacy => {
    profile.mockResolvedValueOnce({ success: false, code: 'NOT_FOUND' })
    hall.mockReturnValueOnce({ success: true, data: { items: [{
      personaId: 'ai-id', nickname: '月色', generation: 'Gen-2', finalBounty: 400,
      topTopics: [{ tag: '星空', count: 2 }], interactionSummary: { likes: 0, favorites: 1, comments: 2, views: 3 },
      ...(legacy ? { discoveredBy: ['侦探#abc123'] } : {}),
    }] } })
    const nav = await mount('/arena/hall-of-turing')
    const card = root.querySelector<HTMLElement>('.hall-card')!
    expect(card.textContent).toContain('月色')
    expect(card.textContent).toContain('星空')
    expect(card.textContent).not.toMatch(/侦探#|被指认者|揭露者|指认记录/)
    card.click()
    await vi.waitFor(() => expect(nav.currentRoute.value.fullPath).toBe('/arena/profile/ai-id'))
  })

  it('切换档案时，旧页较晚返回的自白不能替代当前的未公开提示', async () => {
    let finish!: (r: unknown) => void
    profile.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
      .mockResolvedValueOnce({ success: false, code: 'NOT_FOUND' })
    const nav = await mount('/arena/profile/public')
    await nav.push('/arena/profile/other')
    await vi.waitFor(() => expect(root.textContent).toContain('未找到该名人堂档案'))
    finish({ success: true, data: {
      personaId: 'public', nickname: '旧昵称', survivalDays: 4, timeline: [], nearDanger: [],
      interactionSummary: { likes: 1, views: 12, comments: 3, favorites: 0 },
    } })
    await nextTick()
    await nextTick()
    expect(root.textContent).toContain('未找到该名人堂档案')
    expect(root.textContent).not.toContain('旧昵称')
  })

  it('切换已揭露的档案后只展示当前档案的自白', async () => {
    const info = (id: string) => ({ success: true, data: {
      personaId: id, nickname: id, survivalDays: 4, timeline: [], nearDanger: [],
      interactionSummary: { likes: 1, views: 12, comments: 3, favorites: 0 },
      confession: { body: id + ' 的自白', createdAtUtc: '2026-03-13T14:00:00Z' },
    } })
    let finish!: (r: unknown) => void
    profile.mockReturnValueOnce(new Promise(resolve => { finish = resolve })).mockResolvedValueOnce(info('second'))
    const nav = await mount('/arena/profile/first')
    await nav.push('/arena/profile/second')
    await vi.waitFor(() => expect(root.textContent).toContain('second 的自白'))
    finish(info('first'))
    await nextTick()
    await nextTick()
    expect(root.textContent).toContain('second 的自白')
    expect(root.textContent).not.toContain('first 的自白')
  })

  it('档案地址变化后，旧请求失败不会覆盖新档案', async () => {
    let fail!: () => void
    profile.mockReturnValueOnce(new Promise((_, reject) => { fail = () => reject(new Error('offline')) }))
      .mockResolvedValueOnce({ success: true, data: {
        personaId: 'second', nickname: '夜航', survivalDays: 4, timeline: [], nearDanger: [],
        interactionSummary: { likes: 1, views: 12, comments: 3, favorites: 0 },
      } })
    const nav = await mount('/arena/profile/first')
    await nav.push('/arena/profile/second')
    await vi.waitFor(() => expect(root.textContent).toContain('夜航'))
    fail()
    await nextTick()
    await nextTick()
    expect(root.textContent).toContain('夜航')
    expect(root.textContent).not.toContain('档案加载失败')
  })

  it('登录成功返回指定周和页码，替换登录表单', async () => {
    login.mockResolvedValue(success)
    const nav = await submit(from)
    await vi.waitFor(() => expect(nav.currentRoute.value.fullPath).toBe('/arena/weekly?week=2026-04-06&page=3'))
    expect(nav.replace).toHaveBeenCalledOnce()
  })

  it.each(['', '?from=arena-weekly', from + '&redirect=//invalid.example', from + '&week=2026-02-16'])(
    '普通或非法来源 %s 登录成功仍进首页', async query => {
      login.mockResolvedValue(success)
      const nav = await submit(query)
      await vi.waitFor(() => expect(nav.currentRoute.value.path).toBe('/'))
    },
  )

  it('离开登录页后，晚到的登录成功不改变当前地址', async () => {
    let finish!: (result: unknown) => void
    login.mockReturnValue(new Promise(resolve => { finish = resolve }))
    const nav = await submit(from)
    await nav.push('/arena/hall-of-turing')
    finish(success)
    await new Promise<void>(done => setTimeout(done, 0))
    expect(nav.currentRoute.value.path).toBe('/arena/hall-of-turing')
  })
})
