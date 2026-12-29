import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, nextTick, reactive } from 'vue'
import type { ForumReportQueueItem } from '@/api/clients'
import { useModerationReportsQueue } from './useModerationReportsQueue'

const api = vi.hoisted(() => ({
  downloadModReportEvidence: vi.fn(),
  listModerationForumReports: vi.fn(),
  getForumPost: vi.fn(),
  getModForumReply: vi.fn(),
  postModReportAcknowledge: vi.fn(),
  patchModerationForumReportStatus: vi.fn(),
}))
const error = vi.hoisted(() => vi.fn())
vi.mock('@/api/clients', () => api)
const session = vi.hoisted(() => ({ current: true }))
const success = vi.hoisted(() => vi.fn())
const grant = reactive({
  canModerate: true, sub: 'owner', forumRole: 'moderator', forumBoardIds: ['tech', 'b'],
  sessionVersion: 1, isCurrentSession: (v: number) => session.current && v === grant.sessionVersion,
})
vi.mock('@/stores/auth', () => ({ useAuthStore: () => grant }))
vi.mock('element-plus', () => ({ ElMessage: { error, success } }))
vi.mock('vue-router', () => ({ useRouter: () => ({}) }))

const first: ForumReportQueueItem = {
  id: 'r1', postId: 'p1', targetId: 'p1', targetType: 'post', status: 'pending',
  boardId: 'tech', boardTitle: '技术', reporterSub: 'u1', reporterDisplayName: '用户',
  createdAtUtc: '2026-12-01T00:00:00Z', updatedAtUtc: '2026-12-01T00:00:00Z',
}
const second = { ...first, id: 'r2' }
const other = { ...first, id: 'r3', postId: 'p2', targetId: 'p2' }
const page = (...items: ForumReportQueueItem[]) => ({ success: true, data: { items, totalCount: items.length } })
const post = (id: string, title = id) => ({
  success: true, data: { id, title, body: '正文', isSticky: false, isFeatured: false, repliesLocked: false },
})
const fail = { success: false, message: '列表不可用' }
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))

function delayed() {
  let resolve!: (value: unknown) => void
  const promise = new Promise(done => { resolve = done })
  return { promise, resolve }
}

let queue: ReturnType<typeof useModerationReportsQueue>
let app: ReturnType<typeof createApp> | undefined
beforeEach(async () => {
  session.current = true
  Object.assign(grant, { forumRole: 'moderator', forumBoardIds: ['tech', 'b'], sessionVersion: 1 })
  api.listModerationForumReports.mockResolvedValue(page(first, second, other))
  api.getForumPost.mockImplementation(async (id: string) => post(id))
  app = createApp({ setup() {
    queue = useModerationReportsQueue()
    return () => null
  } })
  app.mount(document.createElement('div'))
  await flush()
})
afterEach(() => {
  app?.unmount()
  vi.restoreAllMocks()
  vi.resetAllMocks()
})

async function filter(status: string) {
  queue.statusFilter.value = status
  queue.onFilterChange()
  await nextTick()
}

describe('举报治理权限', () => {
  it.each(['switch', 'unmount', 'boards', 'role', 'same'])('%s 返回的证据包只在原授权仍有效时下载', async mode => {
    const url = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:evidence')
    const release = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined)
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined)
    const pending = delayed()
    api.downloadModReportEvidence.mockReturnValueOnce(pending.promise)
    const action = queue.exportReportEvidence({ ...first, status: 'resolved' })
    expect(api.downloadModReportEvidence).toHaveBeenCalledWith('r1')
    if (mode === 'unmount') {
      app?.unmount()
      app = undefined
    } else if (mode === 'switch') session.current = false
    else if (mode === 'boards') grant.forumBoardIds = ['b']
    else if (mode === 'role') grant.forumRole = 'admin'
    else grant.forumBoardIds = ['b', 'tech']
    pending.resolve({ success: true, data: new Blob(['evidence']) })
    await action
    const count = mode === 'same' ? 1 : 0
    expect(url).toHaveBeenCalledTimes(count)
    expect(click).toHaveBeenCalledTimes(count)
    expect(release).toHaveBeenCalledTimes(count)
    expect(success).toHaveBeenCalledTimes(count)
    expect(error).not.toHaveBeenCalled()
  })

  it('同账号缩权立即清除预览和处置弹窗，迟到决定不能影响新范围', async () => {
    queue.toggleReportRow(first)
    queue.openSanctionDialog(first, 'mute')
    await flush()
    expect(queue.governancePostSnapshotList(first)).toHaveLength(1)
    const pending = delayed()
    api.postModReportAcknowledge.mockReturnValueOnce(pending.promise)
    const action = queue.acknowledgeReport(first)
    const narrower = delayed()
    api.listModerationForumReports.mockReturnValueOnce(narrower.promise)
    grant.forumBoardIds = ['b']
    await nextTick()
    expect(queue.items.value).toEqual([])
    expect(queue.sanctionDialogOpen.value).toBe(false)
    expect(queue.governancePostSnapshotList(first)).toEqual([])
    narrower.resolve(page({ ...other, boardId: 'b' }))
    pending.resolve({ success: true })
    await action
    await flush()
    expect(api.listModerationForumReports).toHaveBeenCalledTimes(2)
    expect(queue.items.value.map(row => row.boardId)).toEqual(['b'])
    expect(success).not.toHaveBeenCalled()
  })
})

describe('举报队列切换', () => {
  it('默认待处理，从第二页切换全部状态只发一次第一页查询', async () => {
    expect(api.listModerationForumReports).toHaveBeenCalledWith(1, 20, 'pending')
    queue.page.value = 2
    await flush()
    api.listModerationForumReports.mockClear()
    await filter('')
    expect(api.listModerationForumReports.mock.calls).toEqual([[1, 20, undefined]])
  })

  it.each([page(first), fail])('旧查询完成不能覆盖新列表或提示过期错误 %#', async (old) => {
    const earlier = delayed()
    api.listModerationForumReports.mockReturnValueOnce(earlier.promise).mockResolvedValueOnce(page(second, other))
    await filter('rejected')
    await filter('resolved')
    earlier.resolve(old)
    await flush()
    expect(queue.items.value).toEqual([second, other])
    expect(queue.totalCount.value).toBe(2)
    expect(error).not.toHaveBeenCalled()
  })

  it('旧响应不能提前结束加载，最新结果可为空', async () => {
    const earlier = delayed()
    const current = delayed()
    api.listModerationForumReports.mockReturnValueOnce(earlier.promise).mockReturnValueOnce(current.promise)
    await filter('rejected')
    await filter('resolved')
    earlier.resolve(page(second))
    await flush()
    expect(queue.loading.value).toBe(true)
    current.resolve(page())
    await flush()
    expect(queue.items.value).toEqual([])
    expect(queue.totalCount.value).toBe(0)
    expect(queue.loading.value).toBe(false)
  })

  it('当前错误清空列表与展开项并提示', async () => {
    queue.toggleReportRow(first)
    api.listModerationForumReports.mockResolvedValueOnce(fail)
    await filter('rejected')
    await flush()
    expect(error).toHaveBeenCalledWith(fail.message)
    expect(queue.expandedReportId.value).toBeNull()
    expect(queue.items.value).toEqual([])
  })
})

describe('举报上下文', () => {
  it.each([
    ['pending_review', 'p1', 'pending_review'],
    ['published', 'p1', 'published'],
    ['published', 'p2', undefined],
    [undefined, 'p1', undefined],
  ] as const)('治理操作仅使用当前工单对应的回复状态 %#', async (state, postId, expected) => {
    const reply = { ...first, targetType: 'reply', targetId: 'reply1' }
    api.getModForumReply.mockResolvedValueOnce(state
      ? { success: true, data: { id: 'reply1', postId, body: '回复', state } }
      : fail)
    queue.toggleReportRow(reply)
    await flush()
    expect(queue.reportContextForRow(reply).replyState).toBe(expected)
  })

  it('受理后保留可见工单并重读上下文，旧预览不能覆盖新预览', async () => {
    const earlier = delayed()
    api.getForumPost.mockReturnValueOnce(earlier.promise)
    queue.toggleReportRow(first)
    api.postModReportAcknowledge.mockResolvedValueOnce({ success: true })
    api.listModerationForumReports.mockResolvedValueOnce(page({ ...first, acknowledgedAtUtc: first.createdAtUtc }))
    await queue.acknowledgeReport(first)
    earlier.resolve(post('p1', '旧主题'))
    await flush()
    expect(queue.expandedReportId.value).toBe('r1')
    expect(queue.governancePostSnapshotList(first)[0].title).toBe('p1')
    expect(queue.statusRowLabel(queue.items.value[0])).toBe('已受理')
  })

  it('处置后移除不在列表中的展开项及跨页迟到的回复', async () => {
    const reply = { ...first, targetType: 'reply', targetId: 'reply1' }
    const earlier = delayed()
    api.getModForumReply.mockReturnValueOnce(earlier.promise)
    queue.toggleReportRow(reply)
    await flush()
    api.patchModerationForumReportStatus.mockResolvedValueOnce({ success: true })
    api.listModerationForumReports.mockResolvedValueOnce(page(other))
    await queue.applyStatus(reply, 'resolved')
    expect(queue.expandedReportId.value).toBeNull()
    queue.toggleReportRow(other)
    earlier.resolve({ success: true, data: { body: '旧回复' } })
    await flush()
    expect(queue.reportPreviewIdleList(first.id)).toEqual([])
    expect(queue.governancePostSnapshotList(other)[0].id).toBe('p2')
  })

  it('同一工单预览正在加载时折叠重开不重复请求', async () => {
    const pending = delayed()
    api.getForumPost.mockReturnValueOnce(pending.promise)
    queue.toggleReportRow(first)
    queue.toggleReportRow(first)
    queue.toggleReportRow(first)
    expect(api.getForumPost).toHaveBeenCalledTimes(1)
    pending.resolve(post('p1'))
    await flush()
    expect(queue.governancePostSnapshotList(first)[0].id).toBe('p1')
  })

  it('同帖多条举报共享已确认状态，迟到的预览不能回滚状态或影响其他主题', async () => {
    queue.toggleReportRow(first)
    await flush()
    const operation = queue.reportContextForRow(first)
    const pending = delayed()
    api.getForumPost.mockReturnValueOnce(pending.promise)
    queue.toggleReportRow(second)
    operation.onPostUpdated({ isSticky: true })
    pending.resolve(post('p1'))
    await flush()
    queue.toggleReportRow(other)
    await flush()
    operation.onPostUpdated({ isFeatured: true, repliesLocked: true })
    expect(queue.governancePostSnapshotList(other)[0].isSticky).toBe(false)
    expect(queue.governancePostSnapshotList(other)[0].isFeatured).toBe(false)
    for (const row of [first, second]) {
      queue.toggleReportRow(row)
      expect(queue.governancePostSnapshotList(row)[0]).toMatchObject({
        id: 'p1', isSticky: true, isFeatured: true, repliesLocked: true,
      })
    }
    queue.onGovernanceDeletedFromQueue()
    await flush()
    expect(queue.governancePostSnapshotList(second)[0].isSticky).toBe(false)
  })
})

describe('举报队列末页收缩', () => {
  const result = (current: number, totalCount: number, items: ForumReportQueueItem[], pageSize = 20) =>
    ({ success: true, data: { items, totalCount, page: current, pageSize } })

  async function openLastPage(current = 2) {
    api.listModerationForumReports.mockResolvedValueOnce(result(current, (current - 1) * 20 + 1, [first]))
    queue.page.value = current
    await flush()
    queue.toggleReportRow(first)
    await flush()
    api.listModerationForumReports.mockClear()
    api.patchModerationForumReportStatus.mockResolvedValueOnce({ success: true })
  }

  it('末页唯一工单被处置后只补查一次第一页，移除已离开的预览', async () => {
    await openLastPage()
    const fallback = delayed()
    api.listModerationForumReports.mockResolvedValueOnce(result(2, 20, []))
      .mockReturnValueOnce(fallback.promise)
    const action = queue.applyStatus(first, 'resolved')
    await flush()
    expect(api.listModerationForumReports.mock.calls).toEqual([[2, 20, 'pending'], [1, 20, 'pending']])
    expect(queue.loading.value).toBe(true)
    fallback.resolve(result(1, 20, [other]))
    await action
    await flush()
    expect(queue.page.value).toBe(1)
    expect(queue.items.value).toEqual([other])
    expect(queue.totalCount.value).toBe(20)
    expect(queue.expandedReportId.value).toBeNull()
    expect(queue.loading.value).toBe(false)
    expect(api.listModerationForumReports).toHaveBeenCalledTimes(2)
  })

  it('总数归零直接重置第一页，不再补查或循环', async () => {
    await openLastPage()
    api.listModerationForumReports.mockResolvedValueOnce(result(2, 0, []))
    await queue.applyStatus(first, 'resolved')
    await flush()
    expect(queue.page.value).toBe(1)
    expect(queue.items.value).toEqual([])
    expect(queue.totalCount.value).toBe(0)
    expect(queue.expandedReportId.value).toBeNull()
    expect(queue.loading.value).toBe(false)
    expect(api.listModerationForumReports.mock.calls).toEqual([[2, 20, 'pending']])
  })

  it('多页收缩按响应页宽直接补查最后有效页，保留当前筛选', async () => {
    await openLastPage(5)
    api.listModerationForumReports.mockResolvedValueOnce(result(5, 21, [], 10))
      .mockResolvedValueOnce(result(3, 21, [other], 10))
    queue.onGovernanceDeletedFromQueue()
    await flush()
    expect(api.listModerationForumReports.mock.calls).toEqual([[5, 20, 'pending'], [3, 10, 'pending']])
    expect(queue.page.value).toBe(3)
    expect(queue.pageSize.value).toBe(10)
    expect(queue.items.value).toEqual([other])
  })

  it('服务端已返回修正页则直接采用，不重复请求', async () => {
    await openLastPage()
    api.listModerationForumReports.mockResolvedValueOnce(result(1, 1, [other], 10))
    await queue.applyStatus(first, 'resolved')
    await flush()
    expect(queue.page.value).toBe(1)
    expect(queue.pageSize.value).toBe(10)
    expect(queue.items.value).toEqual([other])
    expect(api.listModerationForumReports).toHaveBeenCalledTimes(1)
  })

  it('补查期间总数归零时停止，空列表不再请求第一页', async () => {
    await openLastPage(4)
    api.listModerationForumReports.mockResolvedValueOnce(result(4, 21, []))
      .mockResolvedValueOnce(result(2, 0, []))
    await queue.applyStatus(first, 'resolved')
    await flush()
    expect(queue.page.value).toBe(1)
    expect(queue.items.value).toEqual([])
    expect(queue.totalCount.value).toBe(0)
    expect(api.listModerationForumReports.mock.calls).toEqual([[4, 20, 'pending'], [2, 20, 'pending']])
  })

  it('补查失败只报告一次错误，结束加载，不保留旧数据', async () => {
    await openLastPage()
    api.listModerationForumReports.mockResolvedValueOnce(result(2, 20, [])).mockResolvedValueOnce(fail)
    await queue.applyStatus(first, 'resolved')
    await flush()
    expect(queue.loading.value).toBe(false)
    expect(queue.expandedReportId.value).toBeNull()
    expect(queue.items.value).toEqual([])
    expect(queue.totalCount.value).toBe(0)
    expect(error).toHaveBeenCalledTimes(1)
    expect(error).toHaveBeenCalledWith(fail.message)
    expect(api.listModerationForumReports).toHaveBeenCalledTimes(2)
  })

  it.each([false, true])('切换筛选后旧响应不回滚新条件（已发补查 %s）', async (correcting) => {
    await openLastPage(4)
    const earlier = delayed()
    if (correcting) api.listModerationForumReports.mockResolvedValueOnce(result(4, 21, []))
    api.listModerationForumReports.mockReturnValueOnce(earlier.promise)
    const action = queue.applyStatus(first, 'resolved')
    await flush()
    const resolved = { ...other, status: 'resolved' as const }
    api.listModerationForumReports.mockResolvedValueOnce(result(1, 1, [resolved]))
    await filter('resolved')
    earlier.resolve(result(correcting ? 2 : 4, 21, correcting ? [second] : []))
    await action
    await flush()
    expect(queue.statusFilter.value).toBe('resolved')
    expect(queue.page.value).toBe(1)
    expect(queue.totalCount.value).toBe(1)
    expect(queue.items.value).toEqual([resolved])
    expect(api.listModerationForumReports.mock.calls).toEqual([
      [4, 20, 'pending'], ...(correcting ? [[2, 20, 'pending']] : []), [1, 20, 'resolved'],
    ])
  })
})

describe('举报队列的跨页面处理', () => {
  it.each(['ack', 'close'])('把所见的更新时间原样用于 %s，冲突后重读原筛选，不重发提交', async kind => {
    const newest = { ...first, acknowledgedAtUtc: first.updatedAtUtc, updatedAtUtc: '2026-12-01T01:21:11.094Z' }
    api.listModerationForumReports.mockResolvedValueOnce(page(newest))
    const operation = kind === 'ack' ? api.postModReportAcknowledge : api.patchModerationForumReportStatus
    operation.mockResolvedValueOnce({ success: false, code: 'REPORT_CHANGED', message: '举报状态已变更，请刷新后重试' })
    queue.toggleReportRow(first)
    if (kind === 'ack') await queue.acknowledgeReport(first)
    else await queue.applyStatus(first, 'resolved')
    expect(operation.mock.calls).toEqual([kind === 'ack'
      ? [first.id, first.updatedAtUtc] : [first.id, 'resolved', first.updatedAtUtc]])
    expect(error).toHaveBeenCalledOnce()
    expect(error.mock.calls[0][0]).toContain('已变更')
    expect(api.listModerationForumReports).toHaveBeenCalledTimes(2)
    expect(api.listModerationForumReports).toHaveBeenLastCalledWith(1, 20, 'pending')
    expect(queue.expandedReportId.value).toBe(first.id)
    expect(queue.items.value[0]).toEqual(newest)
    expect(queue.statusRowLabel(queue.items.value[0])).toBe('已受理')
  })

  it.each(['REPORT_NOT_PENDING', 'NOT_FOUND'])('已结案或消失时 %s 移除过时的待处理工单', async code => {
    api.postModReportAcknowledge.mockResolvedValueOnce({ success: false, code })
    api.listModerationForumReports.mockResolvedValueOnce(page(other))
    queue.toggleReportRow(first)
    await queue.acknowledgeReport(first)
    expect(queue.expandedReportId.value).toBeNull()
    expect(queue.items.value).toEqual([other])
    expect(api.postModReportAcknowledge).toHaveBeenCalledOnce()
  })

  it('不同记录可分别处理，同一记录不能在另一操作未完成时重复受理或结案', async () => {
    const one = delayed()
    const two = delayed()
    api.postModReportAcknowledge.mockReturnValueOnce(one.promise).mockResolvedValue(fail)
    api.patchModerationForumReportStatus.mockReturnValueOnce(two.promise).mockResolvedValue(fail)
    const saving = queue.acknowledgeReport(first)
    const otherSaving = queue.applyStatus(second, 'resolved')
    await queue.acknowledgeReport(first)
    await queue.applyStatus(first, 'rejected')
    expect(api.postModReportAcknowledge).toHaveBeenCalledOnce()
    expect(api.patchModerationForumReportStatus).toHaveBeenCalledOnce()
    one.resolve(fail)
    await saving
    expect(queue.busyIds.has(first.id)).toBe(false)
    expect(queue.busyIds.has(second.id)).toBe(true)
    two.resolve(fail)
    await otherSaving
    expect(queue.busyIds.size).toBe(0)
    expect(api.listModerationForumReports).toHaveBeenCalledOnce()
  })

  it.each(['leave', 'switch'])('%s 后不显示上一个治理页面的提示或重新查询', async mode => {
    const saving = delayed()
    api.patchModerationForumReportStatus.mockReturnValueOnce(saving.promise)
    const action = queue.applyStatus(first, 'resolved')
    if (mode === 'leave') {
      app?.unmount()
      app = undefined
    } else session.current = false
    saving.resolve({ success: false, code: 'REPORT_CHANGED' })
    await action
    expect(error).not.toHaveBeenCalled()
    expect(api.listModerationForumReports).toHaveBeenCalledOnce()
    await queue.acknowledgeReport(first)
    expect(api.postModReportAcknowledge).not.toHaveBeenCalled()
  })
})
