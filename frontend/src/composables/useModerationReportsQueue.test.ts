import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, nextTick } from 'vue'
import type { ForumReportQueueItem } from '@/api/clients'
import { useModerationReportsQueue } from './useModerationReportsQueue'

const api = vi.hoisted(() => ({
  listModerationForumReports: vi.fn(),
  getForumPost: vi.fn(),
  getModForumReply: vi.fn(),
  postModReportAcknowledge: vi.fn(),
  patchModerationForumReportStatus: vi.fn(),
}))
const error = vi.hoisted(() => vi.fn())
vi.mock('@/api/clients', () => api)
vi.mock('@/stores/auth', () => ({ useAuthStore: () => ({ canModerate: true }) }))
vi.mock('element-plus', () => ({ ElMessage: { error, success: vi.fn() } }))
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
let app: ReturnType<typeof createApp>
beforeEach(async () => {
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
  app.unmount()
  vi.resetAllMocks()
})

async function filter(status: string) {
  queue.statusFilter.value = status
  queue.onFilterChange()
  await nextTick()
}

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
