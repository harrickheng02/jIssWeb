import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick, type Component } from 'vue'
import { createPinia, disposePinia } from 'pinia'
import ElementPlus, { ElMessage } from 'element-plus'
import AuthView from './AuthView.vue'
import AdminArenaDashboardView from './AdminArenaDashboardView.vue'
import type { RegistrationPanelDto } from '@/api/clients'

const { status, dashboard, register } = vi.hoisted(() => ({ status: vi.fn(), dashboard: vi.fn(), register: vi.fn() }))
vi.mock('@/api/clients', () => ({ getRegistrationStatus: status, getArenaDashboard: dashboard, register }))
vi.mock('@/stores/auth', () => ({ useAuthStore: () => ({ canAdmin: true }) }))
vi.mock('@/components/reporting/CommunityPeriodReport.vue', () => ({ default: () => null }))
vi.mock('vue-router', () => ({ useRouter: () => ({}) }))
vi.mock('vue-turnstile', () => ({ default: () => null }))

let teardown: () => void
afterEach(() => {
  teardown()
  vi.unstubAllEnvs()
  vi.restoreAllMocks()
  vi.resetAllMocks()
})

async function mount(view: Component) {
  const root = document.createElement('div')
  document.body.appendChild(root)
  const app = createApp(view)
  const pinia = createPinia()
  app.use(pinia).use(ElementPlus)
  app.component('router-link', (_, { slots }) => h('a', slots.default?.()))
  teardown = () => {
    app.unmount()
    root.remove()
    disposePinia(pinia)
  }
  app.mount(root)
  await nextTick()
  await nextTick()
  return root
}

async function registrationForm() {
  vi.stubEnv('VITE_TURNSTILE_SITE_KEY', '')
  const root = await mount(AuthView)
  root.querySelector<HTMLElement>('#tab-register')!.click()
  await nextTick()
  const panel = root.querySelector('#pane-register')!
  // 填齐必填项，排除表单不完整导致的按钮禁用。
  for (const input of panel.querySelectorAll<HTMLInputElement>('input[type=email], input[type=password]')) {
    input.value = input.type === 'email' ? 'member@example.test' : 'Example123'
    input.dispatchEvent(new Event('input', { bubbles: true }))
  }
  panel.querySelector<HTMLInputElement>('input[type=checkbox]')!.click()
  await nextTick()
  return { panel, submit: panel.querySelector<HTMLButtonElement>('button.auth-page__submit')! }
}

describe('注册页名额提示', () => {
  it.each([
    [false, 0, '当前暂未开放注册', true],
    [false, -1, '当前暂未开放注册', true],
    [true, 0, '今日注册名额已满，请明天再试', true],
    [true, 7, '今日全站剩余名额 7 个', false],
    [true, -1, '今日全站注册名额不限', false],
  ] as const)('enabled=%s remainingToday=%i 时显示「%s」', async (enabled, remainingToday, message, disabled) => {
    status.mockResolvedValue({ success: true, data: { enabled, remainingToday } })
    const { panel, submit } = await registrationForm()
    expect(submit.disabled).toBe(disabled)
    expect([...panel.querySelectorAll('.auth-page__alert')].map(el => el.textContent?.trim())).toEqual([message])
  })

  it('状态在途或查询失败时不猜测名额，不阻止提交', async () => {
    let reject!: () => void
    status.mockImplementation(() => new Promise((_, fail) => { reject = () => fail(new Error('offline')) }))
    const { panel, submit } = await registrationForm()
    expect(panel.querySelector('.auth-page__alert')).toBeNull()
    expect(submit.disabled).toBe(false)
    reject()
    await nextTick()
    await nextTick()
    expect(panel.querySelector('.auth-page__alert')).toBeNull()
    expect(submit.disabled).toBe(false)
  })

  it('提交被日上限拒绝时只提示服务端结果，不再展示旧余量', async () => {
    status.mockResolvedValue({ success: true, data: { enabled: true, remainingToday: 7 } })
    register.mockRejectedValue({ response: { data: { code: 'REGISTRATION_DAILY_CAP_REACHED' } } })
    vi.spyOn(console, 'error').mockImplementation(() => {})
    vi.spyOn(ElMessage, 'error').mockReturnValue({ close: vi.fn() })
    const { panel, submit } = await registrationForm()
    submit.click()
    await vi.waitFor(() => expect(panel.textContent).toContain('今日注册名额已满，请明天再试'))
    expect(panel.textContent).not.toContain('今日全站剩余名额')
  })
})

function result(registration: RegistrationPanelDto) {
  return {
    success: true,
    data: {
      systemHealth: { llmProfiles: [], pendingReveal: [] },
      economy: { netFlowRatioPct: 0, aiqi: 0 },
      gameplay: { nextRevealAtUtc: '2026-11-20T14:00:00Z', weeklyAccusations: 19, legendaryPreyCount: 7 },
      queue: { pendingReports: [], agentAlerts: [] },
      community: {},
      registration,
    },
  }
}

it('注册流入投影不可用时隐藏指标与容量，刷新后能区分关闭和不限', async () => {
  const base = { todayRegistered: 0, todayVerified: 0, pendingVerification: 0, dailyCap: 20, remainingToday: 0 }
  dashboard
    .mockResolvedValueOnce(result({ ...base, enabled: true, available: false }))
    .mockResolvedValueOnce(result({ ...base, enabled: false, available: true, todayRegistered: 1 }))
    .mockResolvedValueOnce(result({ ...base, enabled: true, available: true, dailyCap: 0, remainingToday: -1 }))
  const root = await mount(AdminArenaDashboardView)
  const panel = [...root.querySelectorAll('section')].find(s => s.querySelector('h2')?.textContent === '注册流入')!
  const refresh = root.querySelector<HTMLButtonElement>('.dashboard-header button')!
  expect(panel.textContent).toContain('注册数据暂不可用')
  expect(panel.querySelector('.metric-row, .gen-row')).toBeNull()
  refresh.click()
  await vi.waitFor(() => expect(panel.textContent).toContain('注册通道已关闭，今日剩余名额为 0'))
  expect(panel.querySelector('.metric-value')?.textContent).toBe('1')
  expect(panel.textContent).not.toContain('今日水位')
  refresh.click()
  await vi.waitFor(() => expect(panel.textContent).toContain('不限'))
  expect(panel.textContent).not.toContain('已关闭')
})
