import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createPinia, disposePinia } from 'pinia'
import { ElButton } from 'element-plus'
import { useAuthStore } from '@/stores/auth'
import ModerationReviewQueueView from './ModerationReviewQueueView.vue'

const { list, approve, reject, confirm, message } = vi.hoisted(() => ({
  list: vi.fn(), approve: vi.fn(), reject: vi.fn(), confirm: vi.fn(),
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
}))
vi.mock('@/api/clients', () => ({
  listModerationReviewQueue: list,
  approveModerationReviewItem: approve,
  rejectModerationReviewItem: reject,
}))
vi.mock('element-plus', async importOriginal => ({
  ...await importOriginal<typeof import('element-plus')>(),
  ElMessage: message,
  ElMessageBox: { confirm },
}))

const row = (id: string) => ({ id, title: id, status: 'pending', reason: '判定依据' })
const result = (items: object[], totalCount = items.length, page = 1, pageSize = 20) =>
  ({ success: true, data: { items, totalCount, page, pageSize } })
const first = result([row('原条目')], 21)
const failure = { success: false, message: '查询失败' }
const token = (sub: string, forumRole = 'moderator') => 'x.' + btoa(JSON.stringify({ sub, forumRole })) + '.sig'
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))

function delay(fn: ReturnType<typeof vi.fn>) {
  let resolve!: (value?: unknown) => void
  fn.mockReturnValueOnce(new Promise(done => { resolve = done }))
  return resolve
}

let teardown: () => void
afterEach(() => {
  teardown()
  localStorage.clear()
  sessionStorage.clear()
  vi.resetAllMocks()
})

async function mount() {
  const root = document.createElement('div')
  const pinia = createPinia()
  const app = createApp(ModerationReviewQueueView).use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('a'))
  list.mockResolvedValue(first)
  confirm.mockResolvedValue(true)
  app.component('el-select', (_, { emit }) => h('input', {
    onClick: () => {
      emit('update:modelValue', 'flagged')
      emit('change', 'flagged')
    },
  }))
  app.component('el-option', () => null)
  app.component('el-button', ElButton)
  for (const name of ['el-icon', 'el-tag']) app.component(name, (_, { slots }) => h('span', slots.default?.()))
  app.component('el-skeleton', () => h('i', { class: 'loading' }))
  app.component('el-pagination', (_, { emit }) => h('div', [
    h('button', { onClick: () => emit('current-change', 2) }, '下一页'),
    h('button', { onClick: () => emit('current-change', 4) }, '第 4 页'),
  ]))
  teardown = () => {
    teardown = () => {}
    app.unmount()
    disposePinia(pinia)
  }
  app.mount(root)
  await flush()
  function button(text: string, index = 0) {
    const buttons = [...root.querySelectorAll('button')].filter(el => el.textContent?.trim() === text)
    expect(buttons[index], text).toBeDefined()
    return buttons[index]!
  }
  return { root, auth, button, filter: () => root.querySelector('input')!.click() }
}

describe('复审队列列表', () => {
  it.each([first, failure])('翻页后立刻切换筛选，仅最新结果可更新列表 %#', async previous => {
    const { root, button, filter } = await mount()
    root.querySelector<HTMLElement>('.review-queue__title')!.click()
    await nextTick()
    expect(root.textContent).toContain('判定依据')
    const finish = delay(list)
    button('下一页').click()
    await nextTick()
    expect(root.querySelector('.review-queue__pager')).toBeNull()
    list.mockResolvedValueOnce(result([{ ...row('原条目'), title: '新结果' }]))
    filter()
    await flush()
    finish(previous)
    await flush()
    expect(list.mock.calls).toEqual([[1, 20, 'pending'], [2, 20, 'pending'], [1, 20, 'flagged']])
    expect(root.textContent).toContain('新结果')
    expect(root.textContent).not.toMatch(/原条目|查询失败|判定依据/)
  })

  it.each([0, 10])('处置末页最后一项后按实际每页条数补查，剩余 %i 项', async count => {
    list.mockResolvedValueOnce(result([row('首页')], 11, 1, 10))
    const { root, button } = await mount()
    list.mockResolvedValueOnce(result([row('末页')], 11, 2, 10))
    button('下一页').click()
    await flush()
    list.mockResolvedValueOnce(result([], count, 2, 10)).mockResolvedValueOnce(result([row('回退')], 10, 1, 10))
    approve.mockResolvedValueOnce({ success: true })
    button('通过').click()
    await flush()
    expect(list.mock.calls).toEqual([
      [1, 20, 'pending'], [2, 10, 'pending'], [2, 10, 'pending'],
      ...(count ? [[1, 10, 'pending']] : []),
    ])
    expect(root.textContent).toContain(count ? '回退' : '暂无待复审内容')
    expect(root.querySelector('.review-queue__pager')).toBeNull()
  })

  it('一次补查尚未完成切换筛选，旧页不继续补查也不覆盖新结果', async () => {
    list.mockResolvedValueOnce(result([row('首页')], 41))
    const { root, button, filter } = await mount()
    list.mockResolvedValueOnce(result([], 20, 2))
    const finish = delay(list)
    button('下一页').click()
    await flush()
    expect(list).toHaveBeenCalledTimes(3)
    list.mockResolvedValueOnce(result([row('筛选后')]))
    filter()
    await flush()
    finish(result([row('过期')]))
    await flush()
    expect(list).toHaveBeenCalledTimes(4)
    expect(root.textContent).toContain('筛选后')
    expect(root.textContent).not.toContain('过期')
  })

  it('补查期间总数再次减少也不连续回退', async () => {
    list.mockResolvedValueOnce(result([row('首页')], 61))
    const { root, button } = await mount()
    list.mockResolvedValueOnce(result([], 40, 4)).mockResolvedValueOnce(result([], 20, 2))
    button('第 4 页').click()
    await flush()
    expect(list.mock.calls.map(args => args[0])).toEqual([1, 4, 2])
    expect(root.textContent).toContain('请刷新')
    button('刷新').click()
    await flush()
    expect(list.mock.calls.map(args => args[0])).toEqual([1, 4, 2, 1])
  })

  it('退出时丢弃未完成的列表请求', async () => {
    const finish = delay(list)
    const { auth, root } = await mount()
    auth.clearAuth()
    finish(first)
    await flush()
    expect(list).toHaveBeenCalledOnce()
    expect(root.querySelector('.review-queue__row')).toBeNull()
  })

  it('查询异常退出加载状态，刷新恢复', async () => {
    list.mockRejectedValueOnce(new Error('断网'))
    const { root, button } = await mount()
    expect(root.textContent).toContain('断网')
    expect(root.textContent).not.toContain('暂无待复审内容')
    expect(root.querySelector('.loading')).toBeNull()
    button('刷新').click()
    await flush()
    expect(root.textContent).toContain('原条目')
    expect(root.textContent).not.toContain('断网')
  })
})

describe('复审裁决', () => {
  it('确认起锁定本行，其他行可独立操作', async () => {
    list.mockResolvedValueOnce(result([row('A'), row('B')]))
    const { button } = await mount()
    confirm.mockImplementation(() => new Promise(() => {}))
    const finish = delay(approve)
    approve.mockResolvedValue(failure)
    button('驳回').click()
    button('驳回').click()
    button('通过').click()
    button('通过', 1).click()
    button('驳回', 1).click()
    expect(confirm).toHaveBeenCalledOnce()
    expect(approve).toHaveBeenCalledExactlyOnceWith('B')
    finish(failure)
    await flush()
    expect(button('通过').disabled).toBe(true)
    expect(button('通过', 1).disabled).toBe(false)
  })

  it('刷新后旧确认不能解除同一条目的新锁，已发出的请求在刷新后仍互斥', async () => {
    const { button } = await mount()
    const old = delay(confirm)
    button('驳回').click()
    button('刷新').click()
    await flush()
    const done = delay(approve)
    button('通过').click()
    old()
    button('刷新').click()
    await flush()
    expect(reject).not.toHaveBeenCalled()
    expect(button('驳回').disabled).toBe(true)
    done(failure)
    await flush()
    expect(button('驳回').disabled).toBe(false)
  })

  it.each(['approved', 'rejected'])('已处置的 %s 行不允许再次提交', async status => {
    list.mockResolvedValueOnce(result([{ ...row('终态'), status }]))
    const { button } = await mount()
    expect(button('通过').disabled).toBe(true)
    expect(button('驳回').disabled).toBe(true)
  })

  it('取消驳回、写入失败后均可继续操作，按键不误切详情', async () => {
    const { root, button } = await mount()
    confirm.mockRejectedValueOnce('cancel')
    button('驳回').click()
    await flush()
    expect(reject).not.toHaveBeenCalled()
    approve.mockRejectedValueOnce(new Error('断网'))
    const accept = button('通过')
    const key = new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true })
    accept.dispatchEvent(key)
    expect(key.defaultPrevented).toBe(false)
    accept.click()
    await flush()
    expect(message.error).toHaveBeenCalledWith('断网')
    expect(accept.disabled).toBe(false)
    expect(root.querySelector('.review-queue__detail')).toBeNull()
    expect(root.querySelector('button[aria-expanded=false]')).not.toBeNull()
  })

  it.each(['筛选', '翻页', '刷新', '换号', '退出', '离页', '续期'])('确认期间%s，只有原会话续期可继续写入', async change => {
    const { auth, button, filter } = await mount()
    const done = delay(confirm)
    reject.mockResolvedValue({ success: true })
    button('驳回').click()
    if (change === '筛选') filter()
    if (change === '翻页') button('下一页').click()
    if (change === '刷新') button('刷新').click()
    if (change === '换号') auth.applyAuthSession(token('b'))
    if (change === '退出') auth.clearAuth()
    if (change === '离页') teardown()
    if (change === '续期') auth.applyAuthSession(token('a') + '2', true)
    done()
    await flush()
    expect(reject).toHaveBeenCalledTimes(change === '续期' ? 1 : 0)
  })

  it('换号立即清除旧列表，过期写回不刷新新账号', async () => {
    const { auth, root, button } = await mount()
    const done = delay(approve)
    button('通过').click()
    list.mockResolvedValueOnce(result([row('B 账户')]))
    auth.applyAuthSession(token('b'))
    await flush()
    done({ success: true })
    await flush()
    expect(root.textContent).toContain('B 账户')
    expect(root.textContent).not.toContain('原条目')
    expect(message.success).not.toHaveBeenCalled()
    expect(list).toHaveBeenCalledTimes(2)
  })

  it.each([
    { success: true },
    { success: false, code: 'ALREADY_HANDLED' },
    { success: false, code: 'TARGET_UNAVAILABLE' },
    { success: false, code: 'TARGET_BUSY' },
  ])('切换筛选后旧提交结果不打断新行确认 %#', async response => {
    const { root, filter, button } = await mount()
    const old = delay(approve)
    button('通过').click()
    list.mockResolvedValueOnce(result([row('新条目')]))
    filter()
    await flush()
    const confirmNew = delay(confirm)
    button('驳回').click()
    old(response)
    await flush()
    expect(list).toHaveBeenCalledTimes(2)
    expect(root.textContent).toContain('新条目')
    expect(message.success).not.toHaveBeenCalled()
    expect(message.error).not.toHaveBeenCalled()
    expect(message.warning).not.toHaveBeenCalled()
    reject.mockResolvedValueOnce({ success: true })
    confirmNew()
    await flush()
    expect(reject).toHaveBeenCalledExactlyOnceWith('新条目')
  })

  it.each(['ALREADY_HANDLED', 'TARGET_BUSY'])('冲突 %s 使用服务端消息并重新加载当前筛选', async code => {
    const { root, filter, button } = await mount()
    filter()
    await flush()
    approve.mockResolvedValueOnce({ success: false, code, message: '服务端说明' })
    list.mockResolvedValueOnce(result([]))
    button('通过').click()
    await flush()
    expect([...message.error.mock.calls, ...message.warning.mock.calls]).toContainEqual(['服务端说明'])
    expect(list).toHaveBeenCalledTimes(3)
    expect(list).toHaveBeenLastCalledWith(1, 20, 'flagged')
    expect(root.textContent).not.toContain('原条目')
    expect(message.success).not.toHaveBeenCalled()
  })

  it.each(['deleted', 'unknown'])('重试时目标状态变为 %s，409 后重新读取并清除旧裁决提示', async contentState => {
    const item = row('中断项')
    list.mockResolvedValueOnce(result([{ ...item, pendingDecision: 'approve', retryAfterUtc: '2026-01-01T00:00:00Z' }]))
    const { root, button } = await mount()
    approve.mockResolvedValueOnce({ success: false, code: 'TARGET_UNAVAILABLE', message: '目标内容不可处置' })
    list.mockResolvedValueOnce(result([{ ...item, contentState, pendingDecision: null, retryAfterUtc: null }]))
    button('重试通过').click()
    await flush()
    expect(message.error).toHaveBeenCalledWith('目标内容不可处置')
    expect(message.success).not.toHaveBeenCalled()
    expect(list).toHaveBeenCalledTimes(2)
    expect(list).toHaveBeenLastCalledWith(1, 20, 'pending')
    expect(root.textContent).not.toContain('重试通过')
    expect(root.querySelector('time')).toBeNull()
    root.querySelector<HTMLButtonElement>('.review-queue__toggle')!.click()
    await nextTick()
    expect(root.querySelector('.review-queue__detail')?.textContent).toContain(contentState)
  })

  it.each(['approve', 'reject'])('未完成的 %s 显示原裁决、重试时间且只可重试同一结论', async decision => {
    const retryAfterUtc = '2037-02-02T03:04:05Z'
    list.mockResolvedValueOnce(result([{ ...row('未完成'), pendingDecision: decision, retryAfterUtc }]))
    const { root, button } = await mount()
    const isApprove = decision === 'approve'
    expect(root.textContent).toContain(isApprove ? '原裁决为通过' : '原裁决为驳回')
    expect(root.querySelector('time')?.dateTime).toBe(retryAfterUtc)
    expect(button(isApprove ? '驳回' : '通过').disabled).toBe(true)
    const action = isApprove ? approve : reject
    action.mockResolvedValueOnce({ success: true })
    button(isApprove ? '重试通过' : '重试驳回').click()
    await flush()
    expect(action).toHaveBeenCalledExactlyOnceWith('未完成')
    expect(isApprove ? reject : approve).not.toHaveBeenCalled()
    expect(list).toHaveBeenCalledTimes(2)
  })
})
