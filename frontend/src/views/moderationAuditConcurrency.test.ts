import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick, ref } from 'vue'
import ModerationAuditFeedView from './ModerationAuditFeedView.vue'
import ForumPostGovernancePanel from '@/components/forum/ForumPostGovernancePanel.vue'

const request = vi.hoisted(() => vi.fn())
const changePost = vi.hoisted(() => vi.fn())
vi.mock('@/api/clients', () => ({
  getForumBoards: async () => ({ success: true, data: [] }),
  listModerationAuditFeed: request,
}))
vi.mock('@/composables/usePostGovernance', () => ({
  usePostGovernance: () => ({
    fetchPost: async () => ({ success: true, data: {} }),
    fetchAuditByPost: request,
    toggleSticky: changePost,
    toggleFeatured: changePost,
    toggleRepliesLocked: changePost,
  }),
}))
vi.mock('@/composables/useCurrentUser', () => ({
  useCurrentUser: () => ({ canModerate: ref(true) }),
}))
vi.mock('@/stores/auth', () => ({ useAuthStore: () => ({ forumRole: 'admin' }) }))
vi.mock('vue-router', () => ({ useRouter: () => ({}) }))
vi.mock('element-plus', () => ({ ElMessage: { success: vi.fn(), error: vi.fn() } }))
vi.mock('@/utils/moderationForumConfirm', () => ({}))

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
  request.mockReset()
  changePost.mockReset()
})

async function mountAudit(view: 'feed' | 'post' | 'report') {
  const reportContext = view === 'report' ? { reportId: 'r1', onPostUpdated: vi.fn() } : undefined
  const root = document.createElement('div')
  const postId = ref('a')
  const app = createApp({
    render: () => view === 'feed'
      ? h(ModerationAuditFeedView)
      : h(ForumPostGovernancePanel, { postId: postId.value, reportContext }),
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
  return { root, click, postId, filter, pending, reportContext }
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
