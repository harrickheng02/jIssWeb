import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope, nextTick, ref } from 'vue'
import { bffApi, modelApi } from '@/api/clients'
import { type ForumFeedSort, useForumHomeFeed } from './useForumHomeFeed'
import { useForumSidebar } from './useForumSidebar'

vi.mock('vue-router', () => ({
  useRoute: () => ({ query: { tag: 'vue' } }),
  useRouter: () => ({}),
}))
vi.mock('@/stores/auth', () => ({ useAuthStore: () => ({ sub: 'member', sessionVersion: 0, isCurrentSession: () => true }) }))
vi.mock('@/utils/authRedirect', () => ({ redirectToLogin: vi.fn() }))

const items = [
  { id: 'popular', publishedAtUtc: '2026-01-01' },
  { id: 'recent', publishedAtUtc: '2026-01-02' },
]
const page = { items, totalCount: 41, page: 1, pageSize: 20 }
const bundle = { posts: page, boards: [{ id: 'tech', title: '技术' }], popularTags: [], announcements: [] }
const ok = (data: unknown) => ({ data: { success: true, data } })
let scope: ReturnType<typeof effectScope>

function start(initial: ForumFeedSort = 'latest') {
  const sort = ref<ForumFeedSort>(initial)
  const feed = scope.run(() => useForumHomeFeed(ref('tech'), sort))!
  return { feed, sort }
}

beforeEach(() => {
  scope = effectScope()
  vi.spyOn(bffApi, 'get').mockResolvedValue(ok(bundle))
  vi.spyOn(modelApi, 'get').mockResolvedValue(ok(page))
})
afterEach(() => {
  scope.stop()
  vi.restoreAllMocks()
})

describe('首页排序', () => {
  it.each(['hot', 'trending', 'featured'] as const)('登录后保留 %s 顺序', async mode => {
    const { feed } = start(mode)
    await vi.waitFor(() => expect(feed.listLoading.value).toBe(false))
    expect(feed.postList.value.map(p => p.id)).toEqual(['popular', 'recent'])
    expect(bffApi.get).toHaveBeenCalledWith('/bff/forum-init', {
      params: expect.objectContaining(mode === 'featured' ? { featured: true } : { sort: mode }),
    })
  })

  it('翻页后切换趋势回到第一页，保留板块和标签', async () => {
    const { feed, sort } = start()
    await vi.waitFor(() => expect(feed.totalPages.value).toBe(3))
    feed.nextPage()
    await nextTick()
    sort.value = 'trending'
    await nextTick()
    expect(modelApi.get).toHaveBeenLastCalledWith('/forum/posts', expect.objectContaining({
      params: { sort: 'trending', page: 1, pageSize: 20, boardId: 'tech', tag: 'vue' },
    }))
    expect(feed.page.value).toBe(1)
  })

  it('迟到的首屏仅补齐初始化数据', async () => {
    let complete!: (r: ReturnType<typeof ok>) => void
    vi.mocked(bffApi.get).mockReturnValueOnce(new Promise(resolve => { complete = resolve }))
    const { feed, sort } = start()
    sort.value = 'trending'
    await vi.waitFor(() => expect(feed.totalCount.value).toBe(41))
    complete(ok({ ...bundle, posts: { items: [], totalCount: 0 } }))
    await vi.waitFor(() => expect(feed.initBundle.value?.boards).toEqual(bundle.boards))
    expect(feed.totalCount.value).toBe(41)
    expect(feed.postList.value).toHaveLength(2)
  })

  it('旧请求失败不覆盖新列表，最新错误仍显示', async () => {
    let reject!: (err: Error) => void
    vi.mocked(bffApi.get).mockReturnValueOnce(new Promise((_, fail) => { reject = fail }))
    const { feed, sort } = start()
    sort.value = 'trending'
    await vi.waitFor(() => expect(feed.totalCount.value).toBe(41))
    reject(new Error('旧错误'))
    await new Promise(resolve => setTimeout(resolve, 0))
    expect(feed.listError.value).toBeNull()
    vi.mocked(modelApi.get).mockRejectedValueOnce(new Error('当前错误'))
    await feed.fetchPosts()
    expect(feed.listError.value).toBe('当前错误')
    expect(feed.totalCount.value).toBe(0)
  })

  it('侧栏沿用版块热门第一页 8 条', async () => {
    await useForumSidebar().loadHotSidebar(8, 'tech')
    expect(modelApi.get).toHaveBeenCalledWith('/forum/posts', expect.objectContaining({
      params: { sort: 'hot', page: 1, pageSize: 8, boardId: 'tech' },
    }))
  })
})

it('登录用户的最新列表保留置顶顺序，本地帖只合入第一页', async () => {
  const pinned = [{ ...items[0], isSticky: true }, items[1]]
  vi.mocked(bffApi.get).mockResolvedValue(ok({ ...bundle, posts: { ...page, items: pinned } }))
  localStorage.setItem('jissweb:forum:local:member:posts', JSON.stringify([
    { id: 'local:1', tags: ['vue'], createdAtUtc: '2026-01-04', board: '技术', title: '本地帖' },
  ]))
  try {
    const { feed } = start()
    await vi.waitFor(() => expect(feed.totalPages.value).toBe(3))
    expect(feed.postList.value.map(p => p.id)).toEqual(['popular', 'local:1', 'recent'])
    feed.nextPage()
    await nextTick()
    await vi.waitFor(() => expect(feed.listLoading.value).toBe(false))
    expect(feed.postList.value.map(p => p.id)).not.toContain('local:1')
  } finally {
    localStorage.removeItem('jissweb:forum:local:member:posts')
  }
})

it('侧栏的旧板块响应不得覆盖新板块', async () => {
  const sidebar = useForumSidebar()
  let complete!: (r: ReturnType<typeof ok>) => void
  vi.mocked(modelApi.get).mockReturnValueOnce(new Promise(resolve => { complete = resolve }))
  const previous = sidebar.loadHotSidebar(8, 'tech')
  await sidebar.loadHotSidebar(8, 'general')
  complete(ok({ ...page, items: [] }))
  await previous
  expect(sidebar.hotSidebarPosts.value).toHaveLength(2)
})
