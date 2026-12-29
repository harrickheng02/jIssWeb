import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import { ElButton } from 'element-plus'
import { useAuthStore } from '@/stores/auth'
import ArenaWeeklyView from './ArenaWeeklyView.vue'

const api = vi.hoisted(() => ({ weeklyRecap: vi.fn(), myWeeklyResults: vi.fn() }))
vi.mock('@/api/weeklyRecap', () => api)

const week = '2026-04-06'
const prior = '2026-03-23'
const ok = (data: unknown) => ({ success: true, data })
const failed = (code = 'FAILED') => ({ success: false, code })
const issue = (date = week, extra: Record<string, unknown> = {}) => ok({
  week: date, page: 1, pageSize: 12, total: 1, publishedAtUtc: '2026-04-17T16:01:00Z',
  previousWeek: date === week ? prior : null, nextWeek: date === prior ? week : null,
  items: [{ postId: 'post-1', title: '告别时刻', nickname: '寻星者', excerpt: '我最难忘的回复。' }],
  ...extra,
})
const mine = (date = week, hits = 2, misses = 1) => ok({ week: date, hits, misses })
const token = (id: string) => 'header.' + btoa(JSON.stringify({ sub: id, forumRole: 'member' })) + '.sig'
const flush = () => new Promise<void>(done => setTimeout(done, 0))
function deferred(fn: ReturnType<typeof vi.fn>) {
  let resolve!: (value: unknown) => void
  fn.mockReturnValueOnce(new Promise(done => { resolve = done }))
  return resolve
}
const root = document.createElement('div')
const text = () => root.textContent?.replace(/\s/g, '') ?? ''
const link = (label: string) => [...root.querySelectorAll('a')].find(a =>
  a.getAttribute('aria-label') === label || a.textContent?.trim() === label)
const click = async (label: string) => {
  const item = [...root.querySelectorAll<HTMLElement>('button, a')].find(b =>
    b.textContent?.trim() === label || b.getAttribute('aria-label') === label)
  expect(item, label).toBeDefined()
  item!.click()
  await flush()
}
let cleanup: (() => void) | undefined
beforeEach(() => {
  vi.resetAllMocks()
  api.weeklyRecap.mockResolvedValue(issue())
  api.myWeeklyResults.mockResolvedValue(mine())
  document.body.appendChild(root)
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  root.remove()
  vi.restoreAllMocks()
  localStorage.clear()
  sessionStorage.clear()
})

async function mount(query = '', logged = false) {
  const pinia = createPinia()
  const app = createApp({ render: () => h(RouterView) }).use(pinia)
  app.component('el-button', ElButton)
  const auth = useAuthStore(pinia)
  if (logged) auth.applyAuthSession(token('one'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/arena/weekly', name: 'arena-weekly', component: ArenaWeeklyView },
      { path: '/posts/:id', name: 'post-detail', component: { render: () => null } },
      ...['/', '/auth', '/me/points', '/me/seasons', '/arena/hall-of-turing', '/skills']
        .map(path => ({ path, component: { render: () => null } })),
    ],
  })
  await router.push('/arena/weekly' + query)
  app.use(router)
  app.mount(root)
  cleanup = () => { app.unmount(); disposePinia(pinia) }
  await flush()
  return { router, auth }
}

describe('图灵场周报', () => {
  it('游客只读公开内容，展示上海日期，阅读和登录均可回到选中周', async () => {
    await mount()
    expect(text()).toContain('图灵场周报')
    expect(text()).toContain('2026年4月6日')
    expect(text()).toContain('4月12日')
    expect(text()).toContain('4月18日')
    expect(text()).toContain('已公开1位AI的自白')
    expect(text()).toContain('寻星者')
    expect(text()).toContain('我最难忘的回复。')
    expect(text()).toContain('静默指认')
    expect(api.myWeeklyResults).not.toHaveBeenCalled()
    expect(link('登录查看我的战绩')?.getAttribute('href')).toBe('/auth?from=arena-weekly&week=' + week)
    expect(link('阅读寻星者的自白')?.getAttribute('href')).toBe('/posts/post-1?from=arena-weekly&week=' + week)
    expect(link('图灵名人堂')?.getAttribute('href')).toBe('/arena/hall-of-turing')
  })

  it('本人只读当前周汇总，明确实际扣分以流水为准', async () => {
    await mount('', true)
    expect(api.myWeeklyResults).toHaveBeenCalledExactlyOnceWith(week)
    expect(text()).toContain('66.7%')
    expect(text()).toContain('仅自己可见')
    expect(text()).toContain('积分明细')
    expect(link('侦探赛季')?.getAttribute('href')).toBe('/me/seasons')
    expect(text()).not.toContain('登录查看我的战绩')
  })

  it('无结算事件不显示零命中率，有误判无命中才显示0%', async () => {
    api.myWeeklyResults.mockResolvedValueOnce(mine(week, 0, 0)).mockResolvedValueOnce(mine(week, 0, 2))
    await mount('', true)
    expect(text()).toContain('本期没有已结算的指认')
    expect(text()).not.toContain('0%')
    await click('刷新周报')
    expect(text()).toContain('0%')
  })

  it('上期与下一期跳过空档，历史返回时重读原期', async () => {
    api.weeklyRecap.mockResolvedValueOnce(issue()).mockResolvedValueOnce(issue(prior)).mockResolvedValueOnce(issue())
    const { router } = await mount('', true)
    api.myWeeklyResults.mockResolvedValueOnce(mine(prior, 1, 1))
    await click('上一期')
    expect(router.currentRoute.value.query.week).toBe(prior)
    expect(api.weeklyRecap).toHaveBeenLastCalledWith({ week: prior, page: 1 })
    expect(text()).toContain('50%')
    expect(link('下一期')?.getAttribute('href')).toBe('/arena/weekly?week=' + week)
    router.back()
    await flush()
    expect(api.myWeeklyResults).toHaveBeenLastCalledWith(week)
    expect(text()).toContain('66.7%')
  })

  it('筛选跨年日期时归入当周，能返回最新一期', async () => {
    const { router } = await mount()
    const date = root.querySelector<HTMLInputElement>('input[type=date]')!
    date.value = '2026-01-01'
    date.dispatchEvent(new Event('input'))
    await nextTick()
    api.weeklyRecap.mockResolvedValueOnce(issue('2025-12-29'))
    await click('查看该周')
    expect(router.currentRoute.value.query.week).toBe('2025-12-29')
    expect(api.weeklyRecap).toHaveBeenLastCalledWith({ week: '2025-12-29', page: 1 })
    await click('最新一期')
    expect(router.currentRoute.value.fullPath).toBe('/arena/weekly')
  })

  it('空末页回到最后一页，阅读和登录链接保留页码', async () => {
    api.weeklyRecap.mockResolvedValueOnce(issue(week, { page: 3, total: 13, items: [] }))
      .mockResolvedValueOnce(issue(week, { page: 2, total: 13 }))
    const { router } = await mount('?week=' + week + '&page=3')
    expect(router.currentRoute.value.query.page).toBe('2')
    expect(api.weeklyRecap).toHaveBeenCalledTimes(2)
    expect(link('登录查看我的战绩')?.getAttribute('href')).toContain('&page=2')
    expect(link('阅读寻星者的自白')?.getAttribute('href')).toContain('&page=2')
    await click('上一页')
    expect(api.weeklyRecap).toHaveBeenLastCalledWith({ week, page: 1 })
  })

  it('合法空周仍可显示本人结果，没有任何战报时不查询个人', async () => {
    api.weeklyRecap.mockResolvedValueOnce(issue(week, { items: [], total: 0 }))
      .mockResolvedValueOnce(issue(week, { items: [], total: 0, week: null, publishedAtUtc: null }))
    await mount('', true)
    expect(text()).not.toContain('0位AI')
    expect(text()).toContain('本期暂无可阅读的自白帖')
    expect(text()).toContain('66.7%')
    await click('刷新周报')
    expect(text()).toContain('还没有已公布的周报')
    expect(text()).not.toContain('66.7%')
    expect(api.myWeeklyResults).toHaveBeenCalledTimes(1)
  })

  it('地址无效不发请求，指定周不可读时没有指认或投递线索', async () => {
    const { router } = await mount('?week=invalid', true)
    expect(text()).toContain('周报地址无效')
    expect(api.weeklyRecap).not.toHaveBeenCalled()
    api.weeklyRecap.mockResolvedValueOnce(failed('UNAVAILABLE'))
    await router.push('/arena/weekly?week=' + week)
    await flush()
    expect(text()).toContain('该期周报暂不可用')
    expect(text()).not.toContain('投递')
    expect(api.myWeeklyResults).not.toHaveBeenCalled()
  })

  it('公开内容和战绩可分别重试，战绩失败不妨碍阅读', async () => {
    api.weeklyRecap.mockResolvedValueOnce(failed())
    api.myWeeklyResults.mockResolvedValueOnce(failed())
    await mount('', true)
    expect(text()).toContain('无法加载周报')
    await click('重试')
    expect(text()).toContain('寻星者')
    expect(text()).toContain('无法读取个人战绩')
    await click('重试战绩')
    expect(text()).toContain('66.7%')
    expect(api.weeklyRecap).toHaveBeenCalledTimes(2)
  })

  it('晚到的旧周不覆盖当前战报，也不触发旧周战绩', async () => {
    const complete = deferred(api.weeklyRecap)
    const { router } = await mount('?week=' + prior, true)
    await router.push('/arena/weekly?week=' + week)
    await flush()
    complete(issue(prior))
    await flush()
    expect(text()).toContain('2026年4月6日')
    expect(api.myWeeklyResults).toHaveBeenCalledExactlyOnceWith(week)
  })

  it('切换账号和退出后不展示上个会话的统计', async () => {
    const complete = deferred(api.myWeeklyResults)
    const { auth } = await mount('', true)
    api.myWeeklyResults.mockResolvedValueOnce(mine(week, 1, 1))
    auth.applyAuthSession(token('two'))
    await flush()
    complete(mine())
    await flush()
    expect(text()).toContain('50%')
    expect(text()).not.toContain('66.7%')
    auth.clearAuth()
    await flush()
    expect(text()).not.toContain('50%')
    expect(text()).toContain('登录查看我的战绩')
    expect(text()).toContain('寻星者')
  })

  it('页面进入浏览器历史缓存时清空本人统计，恢复后重查下架内容', async () => {
    await mount('', true)
    expect(text()).toContain('66.7%')
    window.dispatchEvent(new Event('pagehide'))
    await nextTick()
    expect(text()).not.toContain('66.7%')
    api.weeklyRecap.mockResolvedValue(issue(week, { items: [], total: 0 }))
    api.myWeeklyResults.mockResolvedValue(mine(week, 1, 0))
    window.dispatchEvent(Object.assign(new Event('pageshow'), { persisted: true }))
    await flush()
    expect(api.weeklyRecap).toHaveBeenCalledTimes(2)
    expect(text()).not.toContain('寻星者')
    expect(text()).toContain('100%')
  })

  it('换期期间不保留旧成绩，迟到的数据不会串期', async () => {
    const complete = deferred(api.myWeeklyResults)
    const { router } = await mount('', true)
    api.weeklyRecap.mockResolvedValueOnce(issue(prior))
    api.myWeeklyResults.mockResolvedValueOnce(mine(prior, 1, 4))
    await router.push('/arena/weekly?week=' + prior)
    await flush()
    complete(mine())
    await flush()
    expect(text()).toContain('20%')
    expect(text()).not.toContain('66.7%')
  })
})
