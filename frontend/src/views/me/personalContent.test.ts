import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, defineComponent, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import { appendLocalReply, persistLocalPostFromCreate } from '@/utils/forumLocalContent'
import MePostsView from './MePostsView.vue'
import MeRepliesView from './MeRepliesView.vue'
import MeFavoritesView from './MeFavoritesView.vue'

const api = vi.hoisted(() => ({
  getMe: vi.fn(),
  listMyForumPosts: vi.fn(),
  listMyForumReplies: vi.fn(),
  listMyForumFavorites: vi.fn(),
  likeForumPost: vi.fn(),
  unlikeForumPost: vi.fn(),
  favoriteForumPost: vi.fn(),
  unfavoriteForumPost: vi.fn(),
  error: vi.fn(),
}))
vi.mock('@/api/clients', () => api)
vi.mock('element-plus', () => ({ ElMessage: { error: api.error } }))
vi.mock('@/components/forum/ArenaAccuseButton.vue', () => ({ default: () => null }))
vi.mock('@/components/forum/AuthorAiBadge.vue', () => ({ default: () => null }))

const root = document.createElement('div')
const token = (sub: string) => 'header.' + btoa(JSON.stringify({ sub })) + '.sig'
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))
const result = (items: unknown[], totalCount = items.length, page = 1) => ({
  success: true, data: { items, totalCount, page, pageSize: 20 },
})
const post = (id: string, state = 'published') => ({
  id, state, title: '主题' + id, excerpt: '内容', board: '讨论', authorId: 'owner', tags: [],
  likes: 5, comments: 2, views: 7, favoriteCount: 1, pendingReview: state === 'pending_review',
  publishedAtUtc: '2026-01-01T00:00:00Z',
})
const reply = (id: string, state = 'published') => ({
  id, state, postId: 'original', postTitle: '原帖标题', postAvailable: true, authorId: 'owner',
  body: '回复' + id, createdAtUtc: '2026-01-02T00:00:00Z', pendingReview: state === 'pending_review',
})
const saved = (id: string) => ({ ...post(id), favoritedByMe: true, favoritedAtUtc: '2026-05-10T00:00:00Z' })
const snapshot = (postId: string, likedByMe: boolean, favoritedByMe: boolean) => ({
  success: true, data: { postId, likedByMe, favoritedByMe, likeCount: 9, favoriteCount: 4 },
})

function seedLocal(owner = 'owner') {
  persistLocalPostFromCreate(owner, {
    id: 'local:' + owner, title: '本机帖子' + owner, authorId: owner,
    boardId: 'general', board: '讨论', tags: [], body: '本机内容',
  })
  appendLocalReply(owner, {
    id: 'local:r', postId: 'local:' + owner, body: '本机回复' + owner, authorId: owner,
  })
}

function delayed(mock: ReturnType<typeof vi.fn>) {
  let resolve!: (value: unknown) => void
  mock.mockReturnValueOnce(new Promise(yes => { resolve = yes }))
  return resolve
}

let cleanup: (() => void) | undefined
async function mount(path: string) {
  const app = createApp({ render: () => h(RouterView) })
  const pinia = createPinia()
  app.use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('owner'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/me/posts', name: 'me-posts', component: MePostsView },
      { path: '/me/replies', name: 'me-replies', component: MeRepliesView },
      { path: '/me/favorites', name: 'me-favorites', component: MeFavoritesView },
      { path: '/posts/:id', name: 'post-detail', component: { render: () => null } },
    ],
  })
  for (const name of ['el-card', 'el-skeleton', 'el-button', 'el-tag', 'el-icon', 'el-link']) {
    app.component(name, defineComponent({
      setup(_, { slots }) {
        return () => h(name === 'el-button' ? 'button' : 'div', slots.default?.())
      },
    }))
  }
  await router.push(path)
  app.use(router)
  app.mount(root)
  cleanup = () => { app.unmount(); disposePinia(pinia) }
  await flush()
  return { router, auth }
}

function action(label: string) {
  const target = Array.from(root.querySelectorAll<HTMLElement>('button, a'))
    .find(el => (el.getAttribute('aria-label') ?? el.textContent?.trim()) === label)
  expect(target, label).toBeDefined()
  return target!
}
const posts = api.listMyForumPosts
const replies = api.listMyForumReplies
const favorites = api.listMyForumFavorites

beforeEach(() => {
  vi.resetAllMocks()
  api.getMe.mockResolvedValue({ success: true, data: { profile: null } })
  for (const list of [posts, replies, favorites]) list.mockResolvedValue(result([]))
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  localStorage.clear()
  sessionStorage.clear()
  vi.restoreAllMocks()
})

describe('个人帖子与回复', () => {
  it('恢复待审页，链接携带准确回复编号，切换到已发布从首页查询', async () => {
    replies.mockResolvedValueOnce(result([reply('r &/一', 'pending_review')], 21, 2))
    const { router } = await mount('/me/replies?state=pending_review&page=2')
    expect(replies).toHaveBeenCalledWith(2, 20, 'pending_review')
    expect(action('审核中').getAttribute('aria-current')).toBe('page')
    expect(root.querySelector('.reply-card')?.textContent).toContain('审核中')
    const link = action('原帖标题') as HTMLAnchorElement
    expect(link.getAttribute('href')).toBe(router.resolve({ name: 'post-detail', params: { id: 'original' }, query: { reply: 'r &/一' } }).href)
    link.click()
    await flush()
    expect(router.currentRoute.value.query.reply).toBe('r &/一')
    replies.mockResolvedValueOnce(result([reply('r', 'pending_review')], 21, 2))
    router.back()
    await flush()
    expect(replies).toHaveBeenLastCalledWith(2, 20, 'pending_review')
    action('已发布').click()
    await flush()
    expect(replies).toHaveBeenLastCalledWith(1, 20, 'published')
    expect(router.currentRoute.value.query).toEqual({ state: 'published' })
    expect(root.textContent).toContain('暂无已发布的回复')
  })

  it('原帖不可见时只保留本人的内容，兼容旧服务端没有标题的可见回复', async () => {
    replies.mockResolvedValueOnce(result([
      { ...reply('唯一'), postAvailable: false, postTitle: '不可显示' },
      { ...reply('兼容'), postTitle: undefined, postAvailable: undefined, updatedAtUtc: '2026-05-12T00:00:00Z' },
    ]))
    await mount('/me/replies')
    expect(root.textContent).toContain('回复唯一')
    expect(root.textContent).toContain('原帖暂不可见')
    expect(root.textContent).not.toContain('不可显示')
    expect(root.querySelectorAll('.reply-card a')).toHaveLength(1)
    expect(action('查看原帖').getAttribute('href')).toContain('reply=')
    expect(root.textContent).toContain('已编辑')
  })

  it.each(['posts', 'replies'])('%s 仅全部首页合入本机内容，不改变分页', async kind => {
    seedLocal()
    seedLocal('other')
    const isPost = kind === 'posts'
    const list = isPost ? posts : replies
    const item = isPost ? post : reply
    const local = isPost ? '本机帖子' : '本机回复'
    list.mockResolvedValueOnce(result([item('首')], 21))
      .mockResolvedValueOnce(result([item('次')], 21, 2))
      .mockResolvedValueOnce(result([item('审', 'pending_review')]))
    const { router } = await mount('/me/' + kind)
    expect(root.textContent).toContain(local + 'owner')
    expect(root.textContent).not.toContain(local + 'other')
    expect(root.textContent).toContain('仅本机')
    action('下一页').click()
    await flush()
    expect(router.currentRoute.value.query.page).toBe('2')
    expect(list).toHaveBeenLastCalledWith(2, 20, 'all')
    expect(root.textContent).not.toContain(local)
    action('审核中').click()
    await flush()
    expect(root.textContent).not.toContain(local)
    expect(list).toHaveBeenLastCalledWith(1, 20, 'pending_review')
    expect(root.querySelector('button[aria-label="收藏"]')).toBeNull()
    expect(root.querySelector('button[aria-label="点赞"]')).toBeNull()
  })

  it.each(['posts', 'replies'])('%s 合入本机内容后仍保留服务端毫秒顺序与同刻顺序', async kind => {
    seedLocal()
    const entries = [
      ['最新', '2026-01-02T00:00:00.020Z'],
      ['其次', '2026-01-02T00:00:00.020Z'],
      ['最早', '2026-01-02T00:00:00Z'],
    ]
    posts.mockResolvedValueOnce(result(entries.map(([id, time]) => ({ ...post(id), publishedAtUtc: time }))))
    replies.mockResolvedValueOnce(result(entries.map(([id, time]) => ({ ...reply(id), createdAtUtc: time }))))
    await mount('/me/' + kind)
    const text = root.textContent!
    expect(text).toContain('仅本机')
    expect(text).toMatch(/最新[\s\S]*其次[\s\S]*最早/)
  })

  it.each(['?state=draft', '?state=', '?state=published&state=all', '?page=-1', '?page=99999999999'])(
    '拒绝无效列表地址 %s，用户可从全部重新进入',
    async suffix => {
      await mount('/me/posts' + suffix)
      expect(posts).not.toHaveBeenCalled()
      expect(root.querySelector('[role=alert]')).not.toBeNull()
      action('全部').click()
      await flush()
      expect(posts).toHaveBeenCalledWith(1, 20, 'all')
    },
  )

  it('筛选迟到的响应与错误不覆盖新页，失败可重试且不暴露服务消息', async () => {
    const resolve = delayed(posts)
    posts.mockRejectedValueOnce(new Error('内部信息')).mockResolvedValueOnce(result([post('新')]))
    await mount('/me/posts')
    action('已发布').click()
    await flush()
    expect(root.querySelector('[role=alert]')).not.toBeNull()
    expect(root.textContent).not.toContain('内部信息')
    action('重试').click()
    await flush()
    resolve(result([post('旧')]))
    await flush()
    expect(root.textContent).toContain('主题新')
    expect(root.textContent).not.toContain('主题旧')
  })

  it('筛选结果不符时提示重试，不能把未筛选列表当成审核列表展示', async () => {
    posts.mockResolvedValueOnce(result([post('错')]))
    await mount('/me/posts?state=pending_review')
    expect(root.querySelector('[role=alert]')).not.toBeNull()
    expect(root.textContent).not.toContain('主题错')
  })

  it('可见时刷新，静默续期不打断，账号切换时立即清空并忽略旧请求', async () => {
    replies.mockResolvedValueOnce(result([reply('旧')]))
    const resolve = delayed(replies)
    const { auth } = await mount('/me/replies')
    auth.applyAuthSession(token('owner'), true)
    await flush()
    expect(replies).toHaveBeenCalledTimes(1)
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible')
    document.dispatchEvent(new Event('visibilitychange'))
    await flush()
    expect(replies).toHaveBeenCalledTimes(2)
    auth.applyAuthSession(token('other'))
    await nextTick()
    expect(root.textContent).not.toContain('回复旧')
    resolve(result([reply('迟到')]))
    await flush()
    expect(root.textContent).not.toContain('回复迟到')
  })
})

describe('我的收藏与独立互动', () => {
  it('按收藏顺序展示时间，不插入本机帖子或状态筛选', async () => {
    seedLocal()
    favorites.mockResolvedValueOnce(result([saved('旧帖'), {
      ...saved('新帖'), publishedAtUtc: '2026-03-20T00:00:00Z', favoritedAtUtc: '2026-04-18T10:00:00Z',
    }]))
    await mount('/me/favorites')
    expect(favorites).toHaveBeenCalledWith(1, 20)
    expect(root.textContent).not.toContain('本机帖子')
    expect(root.textContent).not.toContain('审核中')
    expect(Array.from(root.querySelectorAll('.post-title'), row => row.textContent?.trim()))
      .toEqual(['主题旧帖', '主题新帖'])
    expect(root.querySelector('time[datetime="2026-05-10T00:00:00Z"]')?.textContent).toContain('收藏')
  })

  it('确认取消后才重新分页，末页消失时回到有效页', async () => {
    favorites.mockResolvedValueOnce(result([saved('末')], 21, 2))
      .mockResolvedValueOnce(result([], 20, 2))
      .mockResolvedValueOnce(result([saved('上')], 20))
    const confirm = delayed(api.unfavoriteForumPost)
    const { router } = await mount('/me/favorites?page=2')
    const button = action('取消收藏') as HTMLButtonElement
    button.click()
    button.click()
    await flush()
    expect(api.unfavoriteForumPost).toHaveBeenCalledTimes(1)
    expect(button.disabled).toBe(true)
    expect(favorites).toHaveBeenCalledTimes(1)
    expect(root.textContent).toContain('主题末')
    confirm(snapshot('末', false, false))
    await flush()
    expect(favorites.mock.calls).toEqual([[2, 20], [2, 20], [1, 20]])
    expect(router.currentRoute.value.query).toEqual({})
    expect(root.textContent).toContain('主题上')
    expect(root.textContent).not.toContain('主题末')
  })

  it.each([{ success: false }, snapshot('别的帖子', false, false), snapshot('末', false, true)])(
    '失败或不匹配的回执不删除收藏，回滚时不覆盖已成功的点赞 %o',
    async response => {
      favorites.mockResolvedValueOnce(result([saved('末')]))
      const confirm = delayed(api.unfavoriteForumPost)
      api.likeForumPost.mockResolvedValueOnce(snapshot('末', true, true))
      await mount('/me/favorites')
      action('取消收藏').click()
      action('点赞').click()
      await flush()
      expect(action('取消点赞').textContent).toContain('9')
      expect(action('收藏').getAttribute('aria-pressed')).toBe('false')
      confirm(response)
      await flush()
      expect(action('取消收藏').getAttribute('aria-pressed')).toBe('true')
      expect(action('取消点赞').textContent).toContain('9')
      expect(favorites).toHaveBeenCalledTimes(1)
      expect(api.error).toHaveBeenCalledTimes(1)
    },
  )

  it('收藏成功后迟到的点赞快照不覆盖收藏', async () => {
    posts.mockResolvedValueOnce(result([post('A')]))
    const resolve = delayed(api.likeForumPost)
    api.favoriteForumPost.mockResolvedValueOnce(snapshot('A', false, true))
    await mount('/me/posts')
    action('点赞').click()
    action('收藏').click()
    await flush()
    expect(action('取消点赞').getAttribute('aria-pressed')).toBe('true')
    resolve(snapshot('A', true, false))
    await flush()
    expect(action('取消收藏').textContent).toContain('4')
    expect(action('取消点赞').textContent).toContain('9')
  })

  it('刷新开始后提交互动，较早的列表不能覆盖已确认的字段', async () => {
    posts.mockResolvedValueOnce(result([post('A')]))
    const old = delayed(posts)
    api.likeForumPost.mockResolvedValueOnce(snapshot('A', true, false))
    await mount('/me/posts')
    action('刷新').click()
    await nextTick()
    action('点赞').click()
    await flush()
    expect(action('取消点赞').textContent).toContain('9')
    old(result([post('A')]))
    await flush()
    expect(action('取消点赞').textContent).toContain('9')
    expect(action('刷新').hasAttribute('disabled')).toBe(false)
  })

  it('同时取消不同条目，第二次提交未结束时不提前移除，也不被首次刷新覆盖', async () => {
    favorites.mockResolvedValueOnce(result([saved('A'), saved('B')]))
      .mockResolvedValueOnce(result([saved('B')])).mockResolvedValueOnce(result([]))
    const first = delayed(api.unfavoriteForumPost)
    const second = delayed(api.unfavoriteForumPost)
    await mount('/me/favorites')
    const buttons = root.querySelectorAll<HTMLButtonElement>('button[aria-label="取消收藏"]')
    buttons[0].click()
    buttons[1].click()
    await nextTick()
    first(snapshot('A', false, false))
    await flush()
    expect(root.textContent).toContain('主题B')
    expect(root.textContent).not.toContain('主题A')
    expect(action('收藏').hasAttribute('disabled')).toBe(true)
    second(snapshot('B', false, false))
    await flush()
    expect(root.textContent).toContain('暂无收藏')
    expect(favorites).toHaveBeenCalledTimes(3)
  })

  it('点赞超时只恢复点赞字段，允许保留且查看已成功的收藏', async () => {
    posts.mockResolvedValueOnce(result([post('A')]))
    api.likeForumPost.mockRejectedValueOnce(new Error('网络异常'))
    api.favoriteForumPost.mockResolvedValueOnce(snapshot('A', false, true))
    await mount('/me/posts')
    action('点赞').click()
    action('收藏').click()
    await flush()
    expect(action('点赞').textContent).toContain('5')
    expect(action('取消收藏').textContent).toContain('4')
    expect(api.error).toHaveBeenCalledTimes(1)
  })

  it('身份或公开状态不符合当前列表时禁止展示', async () => {
    posts.mockResolvedValueOnce(result([{ ...post('别人'), authorId: 'another' }]))
      .mockResolvedValueOnce(result([post('旧草稿', 'draft')]))
    favorites.mockResolvedValueOnce(result([post('隐私', 'pending_review')]))
    const { router } = await mount('/me/posts')
    expect(root.textContent).not.toContain('主题别人')
    action('重试').click()
    await flush()
    expect(root.textContent).not.toContain('主题旧草稿')
    await router.push('/me/favorites')
    await flush()
    expect(root.textContent).not.toContain('主题隐私')
    expect(root.querySelector('[role=alert]')).not.toBeNull()
  })

  it('同一账号重登后旧取消回执不能触发新会话刷新', async () => {
    favorites.mockResolvedValue(result([saved('A')]))
    const resolve = delayed(api.unfavoriteForumPost)
    const { auth } = await mount('/me/favorites')
    action('取消收藏').click()
    await nextTick()
    auth.applyAuthSession(token('owner'))
    await flush()
    expect(favorites).toHaveBeenCalledTimes(2)
    resolve(snapshot('A', false, false))
    await flush()
    expect(favorites).toHaveBeenCalledTimes(2)
    expect(action('取消收藏').getAttribute('aria-pressed')).toBe('true')
    expect(api.error).not.toHaveBeenCalled()
  })
})
