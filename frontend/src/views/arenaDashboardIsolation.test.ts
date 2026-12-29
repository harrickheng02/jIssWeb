import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp, nextTick } from 'vue'
import { createPinia, disposePinia } from 'pinia'
import { ElButton, ElSwitch } from 'element-plus'
import AdminArenaDashboardView from './AdminArenaDashboardView.vue'
import { useAuthStore } from '@/stores/auth'

const { weekly, period } = vi.hoisted(() => ({ weekly: vi.fn(), period: vi.fn() }))
vi.mock('@/api/clients', () => ({ getArenaDashboard: weekly, getCommunityPosts: period }))

const failed = (status: number) => ({ isAxiosError: true, response: { status } })
const aggregate = {
  success: true,
  data: {
    systemHealth: { llmProfiles: [], pendingReveal: [] },
    economy: { netFlowRatioPct: 0, aiqi: 0 },
    gameplay: { nextRevealAtUtc: '2026-11-20T14:00:00Z', weeklyAccusations: 19, legendaryPreyCount: 7 },
    queue: { pendingReports: [], agentAlerts: [] },
    community: { weeklyPostsTotal: 13 },
  },
}

let teardown: () => void
afterEach(() => {
  teardown()
  vi.restoreAllMocks()
  vi.useRealTimers()
  vi.resetAllMocks()
})

async function mount(role: 'admin' | 'moderator' = 'admin') {
  const root = document.createElement('div')
  document.body.appendChild(root)
  const pinia = createPinia()
  const app = createApp(AdminArenaDashboardView)
  app.use(pinia)
  app.component('el-button', ElButton)
  app.component('el-switch', ElSwitch)
  useAuthStore(pinia).applyAuthSession('header.' + btoa(JSON.stringify({ sub: 'viewer', forumRole: role })) + '.sig')
  teardown = () => {
    teardown = () => {}
    app.unmount()
    root.remove()
    disposePinia(pinia)
  }
  app.mount(root)
  await nextTick()
  await nextTick()
  return root
}

const dates = ['2026-05-01', '2026-05-03']
const inputs = (root: HTMLElement) => [...root.querySelectorAll<HTMLInputElement>('input[type=date]')]

async function queryDates(root: HTMLElement) {
  expect(inputs(root)).toHaveLength(2)
  inputs(root).forEach((field, index) => {
    field.value = dates[index]
    field.dispatchEvent(new Event('input', { bubbles: true }))
  })
  period.mockResolvedValueOnce({ postsTotal: 4, postsAi: 1, postsHuman: 3 })
  root.querySelector<HTMLButtonElement>('.period-controls button')!.click()
  await vi.waitFor(() => expect(root.textContent).toContain('共 4 帖'))
  expect(period).toHaveBeenCalledExactlyOnceWith('2026-04-30T16:00:00.000Z', '2026-05-03T16:00:00.000Z')
}

describe('仪表盘周报与管理员日期统计相互独立', () => {
  it.each(['admin', 'moderator'] as const)('%s 游戏进展只有汇总，旧名单也不渲染', async role => {
    weekly.mockResolvedValueOnce({ success: true, data: { ...aggregate.data, gameplay: {
      ...aggregate.data.gameplay, topDetectives: [{ userId: 'private-player', count: 5 }],
      legendaryPrey: [{ personaId: 'private-target', survivedWeeks: 9, currentBounty: 500 }],
    } } })
    const root = await mount(role)
    const panel = [...root.querySelectorAll('section')].find(el => el.querySelector('h2')?.textContent === '游戏进展')!
    expect(panel.textContent).toContain('本周指认次数19')
    expect(panel.textContent).toContain('传说级猎物总数7')
    expect(panel.textContent).not.toMatch(/private-|最活跃侦探|次指认|Top 3/)
  })

  it('周报首次返回 500 时仍允许管理员按日期查询', async () => {
    weekly.mockRejectedValueOnce(failed(500))
    const root = await mount()
    expect(root.textContent).toContain('仪表盘加载失败')
    expect(period).not.toHaveBeenCalled()
    await queryDates(root)
  })

  it('周报手动刷新失败再重试，保留已选日期与查询结果', async () => {
    weekly.mockResolvedValueOnce(aggregate).mockRejectedValueOnce(failed(500)).mockResolvedValueOnce(aggregate)
    const root = await mount()
    await queryDates(root)
    root.querySelector<HTMLButtonElement>('.dashboard-header button')!.click()
    await vi.waitFor(() => expect(root.querySelector('.dashboard-error')).not.toBeNull())
    expect(inputs(root).map(field => field.value)).toEqual(dates)
    expect(root.textContent).toContain('共 4 帖')
    root.querySelector<HTMLButtonElement>('.dashboard-error button')!.click()
    await vi.waitFor(() => expect(root.textContent).toContain('周活人类'))
    expect(inputs(root).map(field => field.value)).toEqual(dates)
    expect(root.textContent).toContain('共 4 帖')
    expect(period).toHaveBeenCalledTimes(1)
  })

  it.each([401, 403])('周报明确拒绝访问时隐藏原有统计（HTTP %i）', async status => {
    weekly.mockResolvedValueOnce(aggregate).mockRejectedValueOnce(failed(status))
    const root = await mount()
    await queryDates(root)
    root.querySelector<HTMLButtonElement>('.dashboard-header button')!.click()
    await vi.waitFor(() => expect(root.querySelector('.dashboard-error')).not.toBeNull())
    expect(root.querySelector('.period-report')).toBeNull()
    expect(root.textContent).not.toContain('共 4 帖')

    // 明确拒绝访问后，后续服务失败也不能重新开放入口。
    weekly.mockRejectedValueOnce(failed(500)).mockResolvedValueOnce(aggregate)
    const retry = root.querySelector<HTMLButtonElement>('.dashboard-error button')!
    retry.click()
    await nextTick()
    await nextTick()
    expect(root.querySelector('.period-report')).toBeNull()
    retry.click()
    await vi.waitFor(() => expect(inputs(root)).toHaveLength(2))
    expect(root.textContent).not.toContain('共 4 帖')
  })

  it('版主在周报正常或服务失败时均无日期入口', async () => {
    weekly.mockResolvedValueOnce(aggregate).mockRejectedValueOnce(failed(500))
    const root = await mount('moderator')
    expect(root.textContent).toContain('周活人类')
    expect(root.querySelector('.period-report')).toBeNull()
    root.querySelector<HTMLButtonElement>('.dashboard-header button')!.click()
    await vi.waitFor(() => expect(root.querySelector('.dashboard-error')).not.toBeNull())
    expect(root.querySelector('.period-report')).toBeNull()
    expect(period).not.toHaveBeenCalled()
  })
})

describe('仪表盘聚合刷新', () => {
  it('同一轮连点手动刷新不并发请求', async () => {
    weekly.mockResolvedValueOnce(aggregate).mockResolvedValueOnce(aggregate)
    const root = await mount()
    const refresh = root.querySelector<HTMLButtonElement>('.dashboard-header button')!
    refresh.click()
    refresh.click()
    expect(weekly).toHaveBeenCalledTimes(2)
  })

  it('默认只更新倒计时，开启后每分钟仅刷新周报，关闭与卸载均停止', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] })
    vi.setSystemTime(new Date('2026-11-20T13:00:00Z'))
    weekly.mockResolvedValue(aggregate)
    const root = await mount()
    await queryDates(root)
    await vi.advanceTimersByTimeAsync(60_000)
    expect(weekly).toHaveBeenCalledTimes(1)
    expect(root.querySelector('.metric-countdown')?.textContent).toContain('59分')
    const toggle = root.querySelector<HTMLInputElement>('[role=switch]')!
    expect(toggle.checked).toBe(false)
    toggle.click()
    await nextTick()
    await vi.advanceTimersByTimeAsync(59_999)
    expect(weekly).toHaveBeenCalledTimes(1)
    await vi.advanceTimersByTimeAsync(1)
    expect(weekly).toHaveBeenCalledTimes(2)
    expect(period).toHaveBeenCalledTimes(1)
    expect(inputs(root).map(field => field.value)).toEqual(dates)
    expect(root.textContent).toContain('共 4 帖')
    toggle.click()
    await nextTick()
    await vi.advanceTimersByTimeAsync(60_000)
    expect(weekly).toHaveBeenCalledTimes(2)
    expect(root.querySelector('.metric-countdown')?.textContent).toContain('57分')
    toggle.click()
    await nextTick()
    teardown()
    expect(vi.getTimerCount()).toBe(0)
  })

  it('页面隐藏、手动请求在途时跳过自动刷新', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
    const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden')
    weekly.mockResolvedValue(aggregate)
    const root = await mount()
    root.querySelector<HTMLInputElement>('[role=switch]')!.click()
    await nextTick()
    await vi.advanceTimersByTimeAsync(60_000)
    expect(weekly).toHaveBeenCalledTimes(1)
    visibility.mockReturnValue('visible')
    let release!: () => void
    weekly.mockImplementationOnce(() => new Promise(resolve => { release = () => resolve(aggregate) }))
    root.querySelector<HTMLButtonElement>('.dashboard-header button')!.click()
    await vi.advanceTimersByTimeAsync(60_000)
    expect(weekly).toHaveBeenCalledTimes(2)
    release()
    await vi.advanceTimersByTimeAsync(60_000)
    expect(weekly).toHaveBeenCalledTimes(3)
  })
})
