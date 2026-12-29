import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createRouter, createMemoryHistory, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import { ElButton } from 'element-plus'
import { useAuthStore } from '@/stores/auth'
import type { ModerationReminder } from '@/api/discussionReminders'
import ModerationRemindersView from './ModerationRemindersView.vue'

const { list, decide } = vi.hoisted(() => ({ list: vi.fn(), decide: vi.fn() }))
vi.mock('@/api/discussionReminders', () => ({ listDiscussionReminders: list, decideReminder: decide }))

const token = (sub: string, forumRole = 'moderator') => 'x.' + btoa(JSON.stringify({ sub, forumRole })) + '.sig'
const row = (id: string, changes: Partial<ModerationReminder> = {}): ModerationReminder => ({
  id, createdAtUtc: '2026-12-28T08:00:00Z', requestedAtUtc: '2026-12-28T08:30:00Z',
  title: '讨论 ' + id, body: '引用 <img src=x> 和一段原文', status: 'requested', kind: 'heated_language',
  board: '综合', targetType: 'reply', postId: 'topic', replyId: 'answer', confidence: 0.94,
  contentState: 'current', feedback: 'unhelpful', reviewReason: 'quotation', ...changes,
})
const result = (items: ModerationReminder[], count = items.length, page = 1) => ({
  success: true, data: { items, totalCount: count, page, pageSize: 20 },
})
const done = (id: string, status: string) => ({ success: true, data: { id, status } })
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))
function delay(fn: ReturnType<typeof vi.fn>) {
  let finish!: (result: unknown) => void
  fn.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  return finish
}
let cleanup: (() => void) | undefined
beforeEach(() => {
  vi.resetAllMocks()
  list.mockResolvedValue(result([row('初始')]))
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  localStorage.clear()
  sessionStorage.clear()
})

async function mount(query = '', role = 'moderator') {
  const root = document.createElement('div')
  const pinia = createPinia()
  const app = createApp({ render: () => h(RouterView) }).use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('owner', role))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/moderation/reminders', name: 'moderation-reminders', component: ModerationRemindersView },
      { path: '/posts/:id', name: 'post-detail', component: { render: () => null } },
    ],
  })
  app.component('el-button', ElButton)
  app.component('el-skeleton', () => h('div', { class: 'loading' }))
  await router.push('/moderation/reminders' + query)
  app.use(router)
  app.mount(root)
  cleanup = () => { app.unmount(); disposePinia(pinia) }
  await flush()
  function button(text: string) {
    const found = Array.from(root.querySelectorAll('button')).find(b => b.textContent?.trim() === text)
    expect(found, text).toBeDefined()
    return found!
  }
  return { root, auth, router, button }
}

describe('治理台交流提醒', () => {
  it('默认显示本人范围的申请与原文，维持后同步空态', async () => {
    const { root, button } = await mount()
    expect(list).toHaveBeenCalledWith('requested', 1, 20)
    for (const text of ['言辞过激', '94%', '综合', '没帮助', '引用他人的话', '讨论 初始', '<img src=x>', '不计入账号处罚']) {
      expect(root.textContent).toContain(text)
    }
    expect(root.querySelector('img')).toBeNull()
    expect(root.querySelector('article a')?.getAttribute('href')).toBe('/posts/topic?reply=answer')
    list.mockResolvedValueOnce(result([]))
    decide.mockResolvedValueOnce(done('初始', 'upheld'))
    button('维持提醒').click()
    await flush()
    expect(decide).toHaveBeenCalledWith('初始', 'uphold', 'requested')
    expect(root.textContent).toContain('已维持提醒')
    expect(root.textContent).toContain('暂无待复核的提醒')
    expect(root.textContent).not.toContain('讨论 初始')
  })

  it.each(['changed', 'unavailable'] as const)('原文 %s 时不展示旧证据，撤销不跳二次确认', async contentState => {
    list.mockResolvedValueOnce(result([row('失效', { contentState })])).mockResolvedValueOnce(result([]))
    const { root, button } = await mount()
    expect(root.querySelector('article a')).toBeNull()
    expect(root.textContent).not.toMatch(/维持提醒|讨论 失效|一段原文/)
    expect(root.textContent).toContain(contentState === 'changed' ? '原文已修改' : '原文暂不可查看')
    const finish = delay(decide)
    const withdraw = button('撤销提醒')
    withdraw.click()
    withdraw.click()
    await nextTick()
    expect(decide).toHaveBeenCalledTimes(1)
    expect(decide).toHaveBeenCalledWith('失效', 'withdraw', 'requested')
    finish(done('失效', 'withdrawn'))
    await flush()
    expect(root.textContent).toContain('已撤销提醒')
  })

  it('已发出和已维持均可撤销，已撤销记录只读，筛选后旧结果不能回填', async () => {
    const { root, button, router } = await mount()
    const finish = delay(list)
    button('全部').click()
    await flush()
    list.mockResolvedValueOnce(result([row('维持', { status: 'upheld' })]))
    button('已维持').click()
    await flush()
    finish(result([row('旧结果')]))
    await flush()
    expect(router.currentRoute.value.query).toEqual({ status: 'upheld' })
    expect(root.textContent).not.toContain('旧结果')
    expect(root.textContent).not.toContain('维持提醒')
    decide.mockResolvedValueOnce(done('维持', 'withdrawn'))
    list.mockResolvedValueOnce(result([]))
    button('撤销提醒').click()
    await flush()
    expect(decide).toHaveBeenCalledWith('维持', 'withdraw', 'upheld')
    list.mockResolvedValueOnce(result([row('已发出', { status: 'active' })]))
    button('已发出').click()
    await flush()
    expect(button('撤销提醒').disabled).toBe(false)
    expect(root.textContent).not.toContain('维持提醒')
    list.mockResolvedValueOnce(result([row('取消', { status: 'withdrawn' })]))
    button('已撤销').click()
    await flush()
    expect(root.textContent).toContain('讨论 取消')
    expect(root.textContent).not.toMatch(/维持提醒|撤销提醒/)
  })

  it('末页处置后只补查仍存在的最后一页，冲突后明确告知并重新核对', async () => {
    list.mockResolvedValueOnce(result([row('最后')], 21, 2))
      .mockResolvedValueOnce(result([], 20, 2))
      .mockResolvedValueOnce(result([row('剩余')], 20, 1))
    decide.mockResolvedValueOnce({ success: false, code: 'REMINDER_CHANGED' })
    const { root, button, router } = await mount('?page=2')
    button('撤销提醒').click()
    await flush()
    await flush()
    expect(list.mock.calls).toEqual([['requested', 2, 20], ['requested', 2, 20], ['requested', 1, 20]])
    expect(router.currentRoute.value.query).toEqual({})
    expect(root.textContent).toContain('状态已变化')
    expect(root.textContent).toContain('讨论 剩余')
    expect(root.textContent).not.toContain('已撤销提醒')
  })

  it('读取和处置异常支持重试，禁止展示服务异常或误报结果', async () => {
    list.mockRejectedValueOnce(new Error('internal error'))
    const { root, button } = await mount()
    expect(root.querySelector('[role="alert"]')).not.toBeNull()
    expect(root.textContent).not.toMatch(/暂无|internal error/)
    button('重试').click()
    await flush()
    decide.mockRejectedValueOnce(new Error('private info'))
    button('维持提醒').click()
    await flush()
    expect(root.textContent).toContain('重试')
    expect(root.textContent).not.toMatch(/已维持提醒|private info/)
    decide.mockResolvedValueOnce({ success: false, code: 'TARGET_UNAVAILABLE' })
    list.mockResolvedValueOnce(result([row('初始', { contentState: 'changed' })]))
    button('维持提醒').click()
    await flush()
    expect(root.textContent).toContain('原文已修改')
    expect(root.textContent).not.toContain('维持提醒')
  })

  it('撤销返回时新筛选仍在加载，旧快照不能恢复操作按钮', async () => {
    const { root, button } = await mount()
    const finish = delay(decide)
    button('撤销提醒').click()
    const stale = delay(list)
    button('全部').click()
    await flush()
    list.mockResolvedValueOnce(result([row('初始', { status: 'withdrawn' })]))
    finish(done('初始', 'withdrawn'))
    await flush()
    stale(result([row('初始')]))
    await flush()
    expect(root.textContent).toContain('讨论 初始')
    expect(root.textContent).not.toMatch(/维持提醒|撤销提醒/)
    expect(list.mock.calls.slice(1)).toEqual([['all', 1, 20], ['all', 1, 20]])
  })

  it('切换筛选期间的处置回包不污染新列表，账号变更立即清除旧内容', async () => {
    const { root, button, auth } = await mount()
    const finish = delay(decide)
    button('撤销提醒').click()
    list.mockResolvedValueOnce(result([row('新筛选', { status: 'active' })]))
    button('已发出').click()
    await flush()
    finish(done('初始', 'withdrawn'))
    await flush()
    expect(root.textContent).toContain('讨论 新筛选')
    expect(root.textContent).not.toContain('已撤销提醒')
    const late = delay(decide)
    button('撤销提醒').click()
    auth.applyAuthSession(token('another', 'member'))
    await nextTick()
    expect(root.textContent).not.toContain('讨论 新筛选')
    late(done('新筛选', 'withdrawn'))
    await flush()
    expect(list).toHaveBeenCalledTimes(2)
    expect(root.textContent).not.toContain('已撤销提醒')
  })

  it('同一账号静默续期时若板块或角色变化，移除旧数据并忽略未完成的操作', async () => {
    const { auth, root, button } = await mount()
    const version = auth.sessionVersion
    const old = delay(decide)
    button('维持提醒').click()
    const narrower = delay(list)
    const scoped = { sub: 'owner', forumRole: 'moderator', forumBoardIds: '["other"]' }
    auth.applyAuthSession('x.' + btoa(JSON.stringify(scoped)) + '.sig', true)
    await nextTick()
    expect(auth.sessionVersion).toBe(version)
    expect(root.textContent).not.toContain('讨论 初始')
    expect(list).toHaveBeenCalledTimes(2)
    narrower(result([row('缩小范围', { board: '其他' })]))
    await flush()
    old(done('初始', 'upheld'))
    await flush()
    expect(root.textContent).toContain('讨论 缩小范围')
    expect(root.textContent).not.toContain('已维持提醒')
    auth.applyAuthSession('x.' + btoa(JSON.stringify({ ...scoped, exp: 9999999999 })) + '.sig', true)
    await flush()
    expect(list).toHaveBeenCalledTimes(2)
    list.mockResolvedValueOnce(result([row('管理员')]))
    auth.applyAuthSession(token('owner', 'admin'), true)
    await flush()
    expect(list).toHaveBeenCalledTimes(3)
    expect(root.textContent).toContain('讨论 管理员')
  })

  it('普通账号和无效状态不触发治理请求', async () => {
    const { auth, router } = await mount('?status=bad', 'member')
    auth.applyAuthSession(token('admin', 'admin'))
    await flush()
    expect(list).not.toHaveBeenCalled()
    await router.replace('/moderation/reminders?status=active&status=all')
    await flush()
    expect(list).not.toHaveBeenCalled()
  })
})
