import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, nextTick } from 'vue'
import { createPinia, disposePinia } from 'pinia'
import { ElButton } from 'element-plus'
import { useAuthStore } from '@/stores/auth'
import MeResearchView from './MeResearchView.vue'

const api = vi.hoisted(() => ({ getResearchStatus: vi.fn(), applyForResearch: vi.fn(), downloadWeekly: vi.fn() }))
vi.mock('@/api/externalAccess', () => api)

const token = (sub: string) => 'h.' + btoa(JSON.stringify({ sub })) + '.s'
const data = (status: string) => ({ success: true, data: {
  status, requestId: status === 'none' ? null : 'first-application',
  requestedAtUtc: '2026-01-01T00:00:00Z', decidedAtUtc: null,
} })
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))
const file = new Blob(['test'])
const ready = { success: true, data: { file, weeks: 2 } }
const save = vi.fn()
let cleanup: (() => void) | undefined

function deferred(fn: ReturnType<typeof vi.fn>) {
  let finish!: (value: unknown) => void
  fn.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  return finish
}

beforeEach(() => {
  vi.resetAllMocks()
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-05-31T16:00:00Z'))
  api.getResearchStatus.mockResolvedValue(data('approved'))
  api.applyForResearch.mockResolvedValue(data('pending'))
  api.downloadWeekly.mockResolvedValue(ready)
  vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:temporary')
  vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined)
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    save(this.download, this.getAttribute('href'))
  })
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
  vi.useRealTimers()
  localStorage.clear()
  sessionStorage.clear()
})

async function mount() {
  const root = document.createElement('div')
  const pinia = createPinia()
  const app = createApp(MeResearchView).use(pinia)
  app.component('el-button', ElButton)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('one'))
  app.mount(root)
  cleanup = () => { app.unmount(); disposePinia(pinia) }
  await flush()
  const find = (label: string) => [...root.querySelectorAll('button')].find(b => b.textContent?.trim() === label)
  const click = async (label: string) => {
    const b = find(label)
    expect(b, label).toBeDefined()
    b!.click()
    await flush()
  }
  const input = async (i: number, value: string) => {
    const item = root.querySelectorAll<HTMLInputElement>('input[type=date]')[i]!
    item.value = value
    item.dispatchEvent(new Event('input'))
    await nextTick()
  }
  return { root, auth, find, click, input }
}

describe('研究数据', () => {
  it('本人申请，刷新后看到授权，不提供直接下载链接', async () => {
    api.getResearchStatus.mockResolvedValueOnce(data('none'))
    const { root, click, find } = await mount()
    expect(find('下载 CSV')).toBeUndefined()
    await click('申请下载权限')
    expect(root.textContent).toContain('等待审核')
    expect(root.textContent).toContain('first-application')
    expect(find('下载 CSV')).toBeUndefined()
    await click('刷新状态')
    expect(find('下载 CSV')).toBeDefined()
    expect(root.querySelector('a[download]')).toBeNull()
  })

  it('仅为等待审核的本人复制完整编号，不能写剪贴板时保留手动复制方式', async () => {
    api.getResearchStatus.mockResolvedValueOnce(data('pending'))
    const writeText = vi.fn().mockResolvedValueOnce(undefined).mockRejectedValueOnce(new Error('blocked'))
    vi.stubGlobal('navigator', { clipboard: { writeText } })
    const { root, click, find } = await mount()
    await click('复制申请编号')
    expect(writeText).toHaveBeenCalledWith('first-application')
    expect(root.textContent).toContain('编号已复制')
    await click('复制申请编号')
    expect(root.textContent).toContain('手动复制')
    expect(root.textContent).toContain('first-application')
    await click('刷新状态')
    expect(find('复制申请编号')).toBeUndefined()
    expect(root.textContent).not.toContain('手动复制')
  })

  it('切换账号后忽略延迟返回的复制确认', async () => {
    api.getResearchStatus.mockResolvedValueOnce(data('pending'))
    const writeText = vi.fn()
    const done = deferred(writeText)
    vi.stubGlobal('navigator', { clipboard: { writeText } })
    const { root, auth, click } = await mount()
    await click('复制申请编号')
    auth.applyAuthSession(token('two'))
    await flush()
    done(undefined)
    await flush()
    expect(root.textContent).not.toContain('编号已复制')
    expect(root.textContent).not.toContain('first-application')
  })

  it('已关闭可重新申请，连点不重复提交', async () => {
    api.getResearchStatus.mockResolvedValueOnce(data('revoked'))
    const finish = deferred(api.applyForResearch)
    const { root, find } = await mount()
    const apply = find('重新申请')!
    apply.click()
    apply.click()
    expect(api.applyForResearch).toHaveBeenCalledTimes(1)
    finish(data('pending'))
    await flush()
    expect(root.textContent).toContain('等待审核')
  })

  it('读取失败可重试，申请失败仍可核对状态', async () => {
    api.getResearchStatus.mockResolvedValueOnce({ success: false }).mockResolvedValueOnce(data('none'))
    api.applyForResearch.mockResolvedValueOnce({ success: false })
    const { root, click } = await mount()
    await click('重试')
    await click('申请下载权限')
    expect(root.textContent).toContain('未能确认')
    await click('刷新状态')
    expect(root.textContent).toContain('已获授权')
  })

  it('默认最近 12 个完整上海周，触发一次 CSV 下载并回收链接', async () => {
    const { root, click } = await mount()
    expect(root.textContent).toContain('2026-03-09')
    expect(root.textContent).toContain('2026-05-25')
    await click('下载 CSV')
    await flush()
    expect(api.downloadWeekly).toHaveBeenCalledWith({ from: '2026-03-09', to: '2026-05-25' })
    expect(URL.createObjectURL).toHaveBeenCalledWith(file)
    expect(save).toHaveBeenCalledWith('arena-weekly-20260309-20260525.csv', 'blob:temporary')
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:temporary')
    expect(root.textContent).toContain('2 周')
  })

  it('支持自选周和 52 周边界，拒绝非周一或过大的时间范围', async () => {
    const { click, input, find, root } = await mount()
    await click('自选周')
    await input(0, '2026-05-19')
    expect(find('下载 CSV')!.disabled).toBe(true)
    expect(root.textContent).toContain('周一')
    await input(0, '2025-05-26')
    expect(find('下载 CSV')!.disabled).toBe(true)
    await input(0, '2025-06-02')
    expect(find('下载 CSV')!.disabled).toBe(false)
    await input(1, '2026-06-01')
    expect(find('下载 CSV')!.disabled).toBe(true)
    await input(1, '2026-02-02')
    await input(0, '2026-02-02')
    await click('下载 CSV')
    expect(api.downloadWeekly).toHaveBeenCalledWith({ from: '2026-02-02', to: '2026-02-02' })
  })

  it('样本不足和未公布都不创建下载文件', async () => {
    api.downloadWeekly.mockResolvedValueOnce({ success: true, data: { weeks: 0, file } })
    const { root, click } = await mount()
    await click('下载 CSV')
    expect(root.textContent).toContain('暂无可导出')
    expect(save).not.toHaveBeenCalled()
  })

  it('授权失效后重新读取进度，停止下载', async () => {
    api.getResearchStatus.mockResolvedValueOnce(data('approved')).mockResolvedValueOnce(data('revoked'))
    api.downloadWeekly.mockResolvedValueOnce({ success: false, code: 'FORBIDDEN' })
    const { root, click, find } = await mount()
    await click('下载 CSV')
    expect(root.textContent).toContain('已关闭')
    expect(find('下载 CSV')).toBeUndefined()
    expect(save).not.toHaveBeenCalled()
  })

  it('下载错误可重试，保留原选择', async () => {
    api.downloadWeekly.mockResolvedValueOnce({ success: false, code: 'REQUEST_FAILED' })
    const { root, click } = await mount()
    await click('近 4 周')
    await click('下载 CSV')
    expect(root.textContent).toContain('下载失败')
    await click('下载 CSV')
    expect(api.downloadWeekly).toHaveBeenLastCalledWith({ from: '2026-05-04', to: '2026-05-25' })
    expect(save).toHaveBeenCalledTimes(1)
  })

  it('切换账号后不保存前一账号迟到的数据', async () => {
    const done = deferred(api.downloadWeekly)
    const { root, auth, click } = await mount()
    await click('下载 CSV')
    api.getResearchStatus.mockResolvedValueOnce(data('none'))
    auth.applyAuthSession(token('two'))
    await flush()
    done(ready)
    await flush()
    expect(root.textContent).not.toContain('first-application')
    expect(root.textContent).toContain('申请下载权限')
    expect(URL.createObjectURL).not.toHaveBeenCalled()
  })

  it('同一账号续期改变角色，重新核对授权并丢弃旧下载', async () => {
    const done = deferred(api.downloadWeekly)
    const { auth, click } = await mount()
    const version = auth.sessionVersion
    await click('下载 CSV')
    auth.applyAuthSession('h.' + btoa(JSON.stringify({ sub: 'one', forumRole: 'moderator' })) + '.s', true)
    done(ready)
    await flush()
    expect(auth.sessionVersion).toBe(version)
    expect(save).not.toHaveBeenCalled()
    expect(api.getResearchStatus).toHaveBeenCalledTimes(2)
  })

  it('离开页面后丢弃待完成的下载', async () => {
    const done = deferred(api.downloadWeekly)
    const { click } = await mount()
    await click('下载 CSV')
    cleanup?.()
    cleanup = undefined
    done(ready)
    await flush()
    expect(save).not.toHaveBeenCalled()
  })
})
