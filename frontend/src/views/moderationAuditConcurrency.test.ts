import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick, ref } from 'vue'
import ModerationAuditFeedView from './ModerationAuditFeedView.vue'
import ForumPostGovernancePanel from '@/components/forum/ForumPostGovernancePanel.vue'

const { fetchPost, confirmDelete, remove, push, success } = vi.hoisted(() => ({
  fetchPost: vi.fn(), confirmDelete: vi.fn(), remove: vi.fn(), push: vi.fn(), success: vi.fn(),
}))
const userId = ref('moderator')
const request = vi.hoisted(() => vi.fn())
const changePost = vi.hoisted(() => vi.fn())
vi.mock('@/api/clients', () => ({
  getForumBoards: async () => ({ success: true, data: [] }),
  listModerationAuditFeed: request,
}))
vi.mock('@/composables/usePostGovernance', () => ({
  usePostGovernance: () => ({
    fetchPost,
    deletePost: remove,
    deleteReply: remove,
    fetchAuditByPost: request,
    toggleSticky: changePost,
    toggleFeatured: changePost,
    toggleRepliesLocked: changePost,
  }),
}))
vi.mock('@/composables/useCurrentUser', () => ({
  useCurrentUser: () => ({ canModerate: ref(true), userId }),
}))
const currentSession = vi.hoisted(() => vi.fn(() => true))
vi.mock('@/stores/auth', () => ({
  useAuthStore: () => ({ forumRole: 'admin', sessionVersion: 1, isCurrentSession: currentSession }),
}))
vi.mock('vue-router', () => ({ useRouter: () => ({ push }) }))
const error = vi.hoisted(() => vi.fn())
vi.mock('element-plus', () => ({ ElMessage: { success, error } }))
vi.mock('@/utils/moderationForumConfirm', () => ({
  confirmDeleteModerationForumPost: confirmDelete,
  confirmDeleteModerationForumReply: confirmDelete,
  confirmDeleteAuthorForumPost: confirmDelete,
}))

function result(label: string, totalCount = 42) {
  return {
    success: true,
    data: { items: [{ id: label, actionLabel: label, occurredAtUtc: '2026-01-01T00:00:00Z' }], totalCount },
  }
}

const failure = { success: false, message: '查询失败' }
const empty = { success: true, data: { items: [], totalCount: 0 } }
const flush = () => new Promise<void>((resolve) => setTimeout(resolve, 0))

let unmount: () => void
afterEach(() => {
  unmount()
  userId.value = 'moderator'
  for (const mock of [fetchPost, confirmDelete, remove, push, success, error, currentSession]) mock.mockReset()
  request.mockReset()
  changePost.mockReset()
})

async function mountAudit(view: 'feed' | 'post' | 'report' | 'panel', replyState?: string) {
  fetchPost.mockImplementation(async (id: string) => ({ success: true, data: { id, comments: 2 } }))
  confirmDelete.mockResolvedValue(true)
  remove.mockResolvedValue({ success: true })
  const onPostUpdated = vi.fn()
  const onPostDeleted = vi.fn()
  const onReplyDeleted = vi.fn()
  const focusReplyId = ref<string>()
  const reportContext = view === 'report' ? { reportId: 'r1', replyState, onPostUpdated: vi.fn() } : undefined
  const root = document.createElement('div')
  const postId = ref('a')
  const app = createApp({
    render: () => view === 'feed'
      ? h(ModerationAuditFeedView)
      : h(ForumPostGovernancePanel, {
        postId: postId.value, focusReplyId: focusReplyId.value, reportContext, onPostDeleted, onReplyDeleted, onPostUpdated,
      }),
  })
  const pending: ((value: unknown) => void)[] = []
  request.mockImplementation(() => new Promise((resolve) => pending.push(resolve)))
  // 保留视图本身的状态和事件，使用轻量组件替代 Element Plus 的渲染。
  app.component('el-card', (_, { slots }) => h('section', slots.default?.()))
  app.directive('loading', (el, { value }) => { el.toggleAttribute('data-loading', value) })
  app.component('el-skeleton', () => h('i', { 'data-loading': '' }))
  app.component('el-button', (_, { slots }) => h('button', slots.default?.()))
  app.component('el-tag', (_, { slots }) => h('span', slots.default?.()))
  app.component('el-drawer', ({ modelValue }, { slots, emit }) => modelValue
    ? h('section', [h('button', { onClick: () => emit('update:modelValue', false) }, '关闭'), slots.default?.()])
    : null)
  app.component('el-table', ({ data }) => h('div', data.map((row: { actionLabel: string }) => row.actionLabel)))
  app.component('el-pagination', ({ total }, { emit }) =>
    h('button', { 'data-total': total, onClick: () => emit('current-change', 2) }, String(total)))
  app.component('el-select', (_, { emit }) => h('input', {
    onClick() {
      emit('update:modelValue', 'post.setFeatured')
      emit('change', 'post.setFeatured')
    },
  }))
  for (const name of ['el-date-picker', 'el-option', 'el-table-column']) app.component(name, () => null)
  const click = (label: string) => {
    const button = [...root.querySelectorAll('button')].find((x) => x.textContent?.trim() === label)
    expect(button).toBeDefined()
    button!.click()
  }
  unmount = () => app.unmount()
  app.mount(root)
  await flush()
  if (view === 'post') click('操作记录')
  await nextTick()
  const filter = () => root.querySelector('input')!.click()
  return { root, click, postId, filter, pending, reportContext, focusReplyId, onPostDeleted, onReplyDeleted, onPostUpdated }
}

describe.each(['feed', 'post'] as const)('%s 审计查询', (view) => {
  it.each([
    [result('新记录'), result('旧记录', 26), '新记录'],
    [result('新记录'), failure, '新记录'],
    [failure, result('旧记录', 26), '查询失败'],
    [empty, result('旧记录', 26), '暂无匹配'],
  ] as const)('保留最新结果 %#', async (latest, old, expected) => {
    const { root, filter, pending } = await mountAudit(view)
    filter()
    expect(request.mock.calls[1].at(-1).action).toBe('post.setFeatured')
    pending[1](latest)
    await flush()
    pending[0](old)
    await flush()
    expect(root.textContent).toContain(expected)
    expect(root.textContent).not.toContain('旧记录')
    const total = root.querySelector('[data-total]')?.getAttribute('data-total')
    expect(total).toBe(expected === '新记录' ? '42' : undefined)
  })

  it('旧请求完成时，仍在等待新查询', async () => {
    const { root, filter, pending } = await mountAudit(view)
    filter()
    pending[0](failure)
    await flush()
    expect(root.querySelector('[data-loading]')).toBeTruthy()
    expect(root.textContent).not.toContain('查询失败')
    pending[1](result('新记录'))
    await flush()
    expect(root.querySelector('[data-loading]')).toBeNull()
  })

  it('从第 2 页重新筛选后，第 2 页的响应不能覆盖第 1 页', async () => {
    const { root, click, filter, pending } = await mountAudit(view)
    pending[0](result('初始记录'))
    await flush()
    click('42')
    await nextTick()
    filter()
    await nextTick()
    expect(request.mock.calls.map(args => args.at(-1).page)).toEqual([1, 2, 1])
    expect(root.querySelector('[data-total]')).toBeNull()
    pending[2](result('新记录'))
    await flush()
    pending[1](result('第 2 页'))
    await flush()
    expect(root.textContent).toContain('新记录')
  })
})

it('切换帖子关闭抽屉，旧请求不能覆盖新帖的操作记录', async () => {
  const { root, postId, pending, click } = await mountAudit('post')
  postId.value = 'b'
  await flush()
  expect(root.textContent).not.toContain('关闭')
  click('操作记录')
  expect(request.mock.calls[1][0]).toBe('b')
  pending[1](result('新帖记录'))
  await flush()
  pending[0](failure)
  await flush()
  expect(root.textContent).toContain('新帖记录')
})

it('重新打开抽屉后不会显示旧请求错误，当前错误可以重试', async () => {
  const { root, pending, click } = await mountAudit('post')
  click('关闭')
  await nextTick()
  click('操作记录')
  pending[1](failure)
  await flush()
  click('重试')
  pending[2](result('重试成功'))
  await flush()
  pending[0](failure)
  await flush()
  expect(root.textContent).toContain('重试成功')
})

describe('举报工单的治理操作', () => {
  it.each([
    ['置顶', 'isSticky'],
    ['加精', 'isFeatured'],
    ['锁帖禁回', 'repliesLocked'],
  ])('切换工单卸载面板后，%s 成功仍通知原工单', async (label, field) => {
    const { click, reportContext } = await mountAudit('report')
    let finish!: (value: unknown) => void
    changePost.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
    click(label)
    expect(changePost).toHaveBeenCalledWith('a', true)
    unmount()
    unmount = () => {}
    finish({ success: true })
    await flush()
    expect(reportContext!.onPostUpdated).toHaveBeenCalledWith({ [field]: true })
  })

  it('操作失败不修改预览状态', async () => {
    const { click, reportContext, root } = await mountAudit('report')
    changePost.mockResolvedValueOnce(failure)
    click('置顶')
    await flush()
    expect(reportContext!.onPostUpdated).not.toHaveBeenCalled()
    expect(root.textContent).not.toContain('取消置顶')
  })
})

function delayResult(mock: ReturnType<typeof vi.fn>) {
  let finish!: (result: unknown) => void
  mock.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  return finish
}

describe('治理面板的操作目标', () => {
  it.each(['删帖', '删除该回复'])('%s冲突不移动工单或减少评论数，换号后不提示', async label => {
    const { click, focusReplyId, onPostDeleted, onReplyDeleted, onPostUpdated } = await mountAudit('report')
    focusReplyId.value = 'reply'
    await nextTick()
    const busy = { success: false, code: 'TARGET_BUSY', message: '目标正在处理中，请稍后重试' }
    remove.mockResolvedValueOnce(busy)
    click(label)
    await flush()
    expect(error).toHaveBeenCalledWith(busy.message)
    expect(success).not.toHaveBeenCalled()
    expect(onPostDeleted).not.toHaveBeenCalled()
    expect(onReplyDeleted).not.toHaveBeenCalled()
    expect(onPostUpdated).not.toHaveBeenCalled()
    const finish = delayResult(remove)
    click(label)
    await flush()
    expect(remove).toHaveBeenCalledTimes(2)
    currentSession.mockReturnValue(false)
    finish(busy)
    await flush()
    expect(error).toHaveBeenCalledTimes(1)
  })

  it.each(['切换帖子', '切换账号', '卸载面板'])('%s后确认旧弹窗不删帖', async (change) => {
    const { click, postId } = await mountAudit('panel')
    const finish = delayResult(confirmDelete)
    click('删帖')
    expect(confirmDelete).toHaveBeenCalledOnce()
    if (change === '切换帖子') postId.value = 'b'
    if (change === '切换账号') userId.value = 'other'
    if (change === '卸载面板') {
      unmount()
      unmount = () => {}
    }
    await flush()
    finish(true)
    await flush()
    expect(remove).not.toHaveBeenCalled()
  })

  it('切换举报回复后再确认，不删除任一回复', async () => {
    const { click, focusReplyId } = await mountAudit('report')
    focusReplyId.value = 'old'
    await nextTick()
    const finish = delayResult(confirmDelete)
    click('删除该回复')
    focusReplyId.value = 'new'
    await nextTick()
    finish(true)
    await flush()
    expect(remove).not.toHaveBeenCalled()
  })

  it.each(['帖子', '账号'])('切换%s后旧帖删除成功不能提示、通知或跳转', async (target) => {
    const { click, postId, onPostDeleted } = await mountAudit('panel')
    const finish = delayResult(remove)
    click('删帖')
    await flush()
    expect(remove).toHaveBeenCalledWith('a', false, undefined)
    if (target === '帖子') postId.value = 'b'
    else userId.value = 'other'
    await flush()
    finish({ success: true })
    await flush()
    expect(push).not.toHaveBeenCalled()
    expect(success).not.toHaveBeenCalled()
    expect(onPostDeleted).not.toHaveBeenCalled()
  })

  it('删除回复返回时已切换举报对象，不刷新新工单', async () => {
    const { click, focusReplyId, onReplyDeleted } = await mountAudit('report')
    focusReplyId.value = 'old'
    await nextTick()
    const finish = delayResult(remove)
    click('删除该回复')
    await flush()
    expect(remove).toHaveBeenCalledWith('a', 'old', { reportId: 'r1' })
    focusReplyId.value = 'new'
    await nextTick()
    finish({ success: true })
    await flush()
    expect(onReplyDeleted).not.toHaveBeenCalled()
    expect(success).not.toHaveBeenCalled()
  })

  it('从举报队列删帖携带工单号并通知刷新，不离开队列', async () => {
    const { click, onPostDeleted } = await mountAudit('report')
    click('删帖')
    await flush()
    expect(remove).toHaveBeenCalledWith('a', false, { reportId: 'r1' })
    expect(onPostDeleted).toHaveBeenCalledOnce()
    expect(push).not.toHaveBeenCalled()
  })

  it('从详情删帖成功照常返回首页', async () => {
    const { click } = await mountAudit('panel')
    click('删帖')
    await flush()
    expect(push).toHaveBeenCalledWith('/')
  })

  it.each(['published', 'pending_review', 'deleted', undefined])('删除举报回复后仅对已确认的公开回复扣评论数 %s', async state => {
    const { click, onPostUpdated, onReplyDeleted, focusReplyId } = await mountAudit('report', state)
    focusReplyId.value = 'reply'
    await nextTick()
    click('删除该回复')
    await flush()
    expect(onReplyDeleted).toHaveBeenCalledWith('reply')
    if (state === 'published') expect(onPostUpdated).toHaveBeenCalledWith({ comments: 1 })
    else expect(onPostUpdated).not.toHaveBeenCalled()
  })

  it('当前举报回复删除成功只通知原工单', async () => {
    const { click, onReplyDeleted, focusReplyId } = await mountAudit('report')
    focusReplyId.value = 'reply'
    await nextTick()
    click('删除该回复')
    await flush()
    expect(remove).toHaveBeenCalledWith('a', 'reply', { reportId: 'r1' })
    expect(onReplyDeleted).toHaveBeenCalledWith('reply')
    expect(push).not.toHaveBeenCalled()
  })

  it('旧帖迟到的加载不能替换新帖的治理状态', async () => {
    const finish = delayResult(fetchPost)
    const { root, postId } = await mountAudit('report')
    postId.value = 'b'
    await flush()
    expect(root.textContent).toContain('置顶')
    finish({ success: true, data: { id: 'a', isSticky: true } })
    await flush()
    expect(root.textContent).not.toContain('取消置顶')
  })

  it('切换账号后旧置顶不回写新账号的队列', async () => {
    const { click, reportContext } = await mountAudit('report')
    const finish = delayResult(changePost)
    click('置顶')
    userId.value = 'other'
    await flush()
    finish({ success: true })
    await flush()
    expect(reportContext!.onPostUpdated).not.toHaveBeenCalled()
    expect(success).not.toHaveBeenCalled()
  })

  it('迟到的置顶仅回写原工单，不更新新帖或弹出消息', async () => {
    const { root, click, postId, reportContext } = await mountAudit('report')
    const finish = delayResult(changePost)
    click('置顶')
    postId.value = 'b'
    await flush()
    finish({ success: true })
    await flush()
    expect(reportContext!.onPostUpdated).toHaveBeenCalledWith({ isSticky: true })
    expect(root.textContent).not.toContain('取消置顶')
    expect(success).not.toHaveBeenCalled()
  })
})
