import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import MeSeasonsView from './MeSeasonsView.vue'

const { get } = vi.hoisted(() => ({ get: vi.fn() }))
vi.mock('@/api/clients', () => ({ accountingApi: { get }, modelApi: {} }))

const root = document.createElement('div')
const token = (sub: string) => 'header.' + btoa(JSON.stringify({ sub })) + '.sig'
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))
const text = () => root.textContent?.replace(/\s/g, '') ?? ''
const control = (label: string) => {
  const item = Array.from(root.querySelectorAll<HTMLElement>('button, a'))
    .find(el => (el.getAttribute('aria-label') ?? el.textContent?.trim()) === label)
  expect(item, label).toBeDefined()
  return item!
}
const score = (value: number) => ({
  score: value, earned: value + 5, deducted: 5, hits: 2, penalties: 1,
})
function statement(period = '2028-05', fields = {}) {
  const quarter = period.includes('Q')
  const current = ['2028-05', '2028-Q2'].includes(period)
  return {
    period, currentQuarter: '2028-Q2', currentMonth: '2028-05',
    status: current ? 'open' : 'archived',
    asOfUtc: '2028-05-12T12:30:00Z',
    startAtUtc: quarter ? '2028-01-01T00:00:00Z' : '2028-05-01T00:00:00Z',
    endAtUtc: quarter ? '2028-04-01T00:00:00Z' : '2028-06-01T00:00:00Z',
    previousPeriod: quarter ? '2027-Q4' : '2028-04', nextPeriod: current ? null : (quarter ? '2028-Q2' : '2028-05'),
    participants: 3,
    mine: { ...score(75), rank: 3, userId: 'private-me' },
    leaders: [{ rank: 1, score: 150, players: 2, nickname: 'private-other' }, { rank: 3, score: 75, players: 1 }],
    months: quarter ? [
      { period: '2028-01', ...score(80) },
      { period: '2028-02', score: 0, hits: 0, penalties: 0, earned: 0, deducted: 0 },
      { period: '2028-03', ...score(-5) },
    ] : [],
    ...fields,
  }
}
const ok = (data = statement()) => ({ data: { success: true, data } })
function delay() {
  let resolve!: (value: unknown) => void
  get.mockReturnValueOnce(new Promise(done => { resolve = done }))
  return resolve
}
let cleanup: (() => void) | undefined

async function mount(query = '') {
  const pinia = createPinia()
  const app = createApp({ render: () => h(RouterView) })
  app.use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('owner'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/me/seasons', name: 'me-seasons', component: MeSeasonsView },
      { path: '/arena/weekly', name: 'arena-weekly', component: { render: () => null } },
      { path: '/me/points', name: 'me-points', component: { render: () => null } },
      { path: '/', name: 'home', component: { render: () => null } },
    ],
  })
  await router.push('/me/seasons' + query)
  app.use(router)
  app.mount(root)
  cleanup = () => { app.unmount(); disposePinia(pinia) }
  await flush()
  return { router, auth }
}

beforeEach(() => {
  get.mockReset()
  get.mockImplementation((_path, { params }) => {
    const period = params.period === 'month' ? '2028-05' : params.period === 'quarter' ? '2028-Q2' : params.period
    return Promise.resolve(ok(statement(period)))
  })
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  vi.useRealTimers()
  vi.restoreAllMocks()
  sessionStorage.clear()
  localStorage.clear()
})

describe('侦探赛季', () => {
  it('只发登录者的周期参数，显示本人分项、同分名次、月季规则与积分入口', async () => {
    await mount()
    expect(get.mock.calls[0]?.[0]).toBe('/points/seasons')
    expect(get.mock.calls[0]?.[1].params).toEqual({ period: 'month' })
    for (const label of ['2028年5月', '进行中', '第3名', '+75', '命中2笔', '+80', '误判扣分1笔', '−5', 'UTC', '可消费余额']) {
      expect(text()).toContain(label)
    }
    const rows = root.querySelectorAll('tbody tr')
    expect(rows).toHaveLength(2)
    expect(rows[0]?.textContent).toContain('2 人')
    expect(rows[1]?.textContent).toContain('我')
    expect(text()).not.toContain('private-')
    expect(control('图灵场周报').getAttribute('href')).toBe('/arena/weekly')
    expect(control('积分明细').getAttribute('href')).toBe('/me/points')
    expect(control('下个月').hasAttribute('disabled')).toBe(true)
    expect(root.querySelector('a[href*="userId"]')).toBeNull()
  })

  it('可回看往季、下钻月份、回到对应季度、浏览器后退和回到本月', async () => {
    const { router } = await mount('?period=2028-Q1')
    expect(text()).toContain('2028年第1季度')
    expect(text()).toContain('已归档')
    expect(text()).toContain('分月战绩')
    expect(control('查看2028年2月赛季').textContent).toContain('未参赛')
    control('查看2028年3月赛季').click()
    await flush()
    expect(router.currentRoute.value.query.period).toBe('2028-03')
    expect(text()).toContain('2028年3月')
    expect(control('季度战绩').getAttribute('href')).toBe('/me/seasons?period=2028-Q1')
    router.back()
    await flush()
    expect(text()).toContain('2028年第1季度')
    control('上一季度').click()
    await flush()
    expect(get.mock.lastCall?.[1].params).toEqual({ period: '2027-Q4' })
    control('回到本季').click()
    await flush()
    expect(get.mock.lastCall?.[1].params).toEqual({ period: 'quarter' })
    control('月赛季').click()
    await flush()
    expect(get.mock.lastCall?.[1].params).toEqual({ period: 'month' })
    control('上个月').click()
    await flush()
    expect(get.mock.lastCall?.[1].params).toEqual({ period: '2028-04' })
    control('回到本月').click()
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/me/seasons')
  })

  it('通过月份输入直接回看，限制未来月份，不跨页面保留选项', async () => {
    const { router } = await mount()
    control('选择月份').click()
    await nextTick()
    const picker = root.querySelector<HTMLInputElement>('input[type=month]')!
    expect(picker.max).toBe('2028-05')
    picker.value = '2028-06'
    picker.dispatchEvent(new Event('input'))
    await nextTick()
    expect(control('查看月赛季').hasAttribute('disabled')).toBe(true)
    picker.value = '2026-09'
    picker.dispatchEvent(new Event('input'))
    await nextTick()
    picker.form?.dispatchEvent(new Event('submit', { cancelable: true }))
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/me/seasons?period=2026-09')
    expect(root.querySelector('input[type=month]')).toBeNull()
    expect(text()).toContain('2026年9月')
  })

  it('区分空赛季、未参赛、零分、负分和榜外个人名次', async () => {
    get.mockResolvedValueOnce(ok(statement('2028-05', { mine: null, participants: 0, leaders: [] })))
    await mount()
    expect(text()).toContain('本期还没有人上榜')
    expect(control('去论坛').getAttribute('href')).toBe('/')
    get.mockResolvedValueOnce(ok(statement('2028-05', { mine: null })))
    control('刷新战绩').click()
    await flush()
    expect(text()).toContain('本期未参赛')
    expect(text()).not.toContain('本期还没有人上榜')
    get.mockResolvedValueOnce(ok(statement('2028-05', { mine: { ...score(0), rank: 12 }, participants: 13 })))
    control('刷新战绩').click()
    await flush()
    expect(text()).toContain('第12名')
    expect(text()).not.toContain('未参赛')
    get.mockResolvedValueOnce(ok(statement('2028-05', { mine: { ...score(-5), rank: 13 }, participants: 13 })))
    control('刷新战绩').click()
    await flush()
    expect(text()).toContain('第13名')
    expect(text()).toContain('−5')
  })

  it('重试保留所选月份，错误信息不直接暴露服务端内容', async () => {
    get.mockRejectedValueOnce(new Error('secret'))
    await mount('?period=2028-01')
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('暂时无法加载')
    expect(text()).not.toContain('secret')
    expect(text()).not.toContain('未参赛')
    control('重试').click()
    await flush()
    expect(get.mock.lastCall?.[1].params).toEqual({ period: '2028-01' })
    expect(text()).toContain('2028年1月')
  })

  it('歧义周期不查询，服务端拒绝的未来周期可直接回到本月', async () => {
    const { router } = await mount('?period=2028-01&period=quarter')
    expect(get).not.toHaveBeenCalled()
    expect(text()).toContain('周期无效')
    get.mockRejectedValueOnce({ isAxiosError: true, response: { status: 400, data: { code: 'INVALID_SEASON' } } })
    await router.push('/me/seasons?period=2099-Q4')
    await flush()
    expect(text()).toContain('周期无效')
    control('回到本月').click()
    await flush()
    expect(text()).toContain('2028年5月')
    expect(get).toHaveBeenCalledTimes(2)
  })

  it('切换周期和账号立即清空旧数据并放弃迟到响应，退出后不再加载', async () => {
    const late = delay()
    const { auth, router } = await mount()
    expect(text()).toContain('正在加载')
    await router.push('/me/seasons?period=2028-Q1')
    await flush()
    expect(get.mock.calls[0]?.[1].signal.aborted).toBe(true)
    late(ok(statement('2028-05', { mine: { ...score(9901), rank: 1 } })))
    await flush()
    expect(text()).not.toContain('9901')
    expect(text()).toContain('2028年第1季度')

    const old = delay()
    control('刷新战绩').click()
    await nextTick()
    get.mockResolvedValueOnce(ok(statement('2028-Q1', { participants: 0, leaders: [], mine: null, months: [] })))
    auth.applyAuthSession(token('reader'))
    await flush()
    old(ok(statement('2028-Q1', { mine: { ...score(9902), rank: 1 } })))
    await flush()
    expect(text()).not.toMatch(/9902|\+75/)
    expect(text()).toContain('本期还没有人上榜')
    const calls = get.mock.calls.length
    auth.clearAuth()
    await nextTick()
    document.dispatchEvent(new Event('visibilitychange'))
    await flush()
    expect(text()).not.toContain('本期还没有人上榜')
    expect(get).toHaveBeenCalledTimes(calls)
  })

  it('跨年时本季自动从零计分，不给未参赛者分配名次', async () => {
    const finish = delay()
    await mount('?period=quarter')
    vi.useFakeTimers()
    finish(ok(statement('2028-Q4', {
      status: 'open', currentQuarter: '2028-Q4', currentMonth: '2028-12',
      asOfUtc: '2028-12-31T23:59:59Z', months: [],
    })))
    await vi.advanceTimersByTimeAsync(10)
    expect(text()).toContain('我的季度得分+75分')
    get.mockResolvedValueOnce(ok(statement('2029-Q1', {
      currentQuarter: '2029-Q1', currentMonth: '2029-01', asOfUtc: '2029-01-01T00:00:01Z',
      status: 'open', participants: 0, mine: null, leaders: [], months: [],
    })))
    await vi.advanceTimersByTimeAsync(3000)
    expect(get.mock.lastCall?.[1].params).toEqual({ period: 'quarter' })
    expect(text()).toContain('2029年第1季度')
    expect(text()).toContain('我的季度得分0分')
    expect(text()).toContain('本期未参赛')
    expect(text()).not.toMatch(/第\d+名|\+75/)
    expect(root.querySelector('tbody')).toBeNull()
  })

  it('跨季时保留明确指定的季度并更新归档状态', async () => {
    const finish = delay()
    await mount('?period=2028-Q1')
    vi.useFakeTimers()
    finish(ok(statement('2028-Q1', {
      status: 'open', currentQuarter: '2028-Q1', currentMonth: '2028-03', asOfUtc: '2028-03-31T23:59:59Z',
    })))
    await vi.advanceTimersByTimeAsync(10)
    expect(text()).toContain('进行中')
    await vi.advanceTimersByTimeAsync(3000)
    expect(get).toHaveBeenCalledTimes(2)
    expect(get.mock.lastCall?.[1].params).toEqual({ period: '2028-Q1' })
    expect(text()).toContain('2028年第1季度')
    expect(text()).toContain('已归档')
    expect(text()).toContain('我的季度得分+75分')
  })

  it('服务端跨月后刷新动态周期，卸载后停止计时', async () => {
    const finish = delay()
    const { router } = await mount()
    vi.useFakeTimers()
    finish(ok(statement('2028-05', { asOfUtc: '2028-05-31T23:59:59Z' })))
    await vi.advanceTimersByTimeAsync(10)
    expect(text()).toContain('2028年5月')
    get.mockResolvedValueOnce(ok(statement('2028-06', {
      currentMonth: '2028-06', asOfUtc: '2028-06-01T00:00:01Z', endAtUtc: '2028-07-01T00:00:00Z', status: 'open',
    })))
    await vi.advanceTimersByTimeAsync(3000)
    expect(get).toHaveBeenCalledTimes(2)
    expect(text()).toContain('2028年6月')
    await router.push('/me/points')
    await vi.advanceTimersByTimeAsync(35 * 86400_000)
    expect(get).toHaveBeenCalledTimes(2)
  })
})
