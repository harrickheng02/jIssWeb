import { afterEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createPinia, disposePinia } from 'pinia'
import { RouterView, createMemoryHistory, createRouter } from 'vue-router'
import ElementPlus from 'element-plus'
import { useAuthStore } from '@/stores/auth'
import AppHeader from '@/components/layout/AppHeader.vue'
import HomeView from './HomeView.vue'

const api = vi.hoisted(() => ({
  getForumInit: vi.fn(),
  getForumBoards: vi.fn(),
  getForumPopularTags: vi.fn(),
  listForumPosts: vi.fn(),
  getForumTagSuggest: vi.fn(),
  createForumPost: vi.fn(),
  createDraft: vi.fn(),
}))
vi.mock('@/api/clients', () => ({
  ...api,
  getMe: async () => ({ success: false }),
}))
vi.mock('@/components/layout/HeaderUserMenu.vue', () => ({ default: () => null }))
vi.mock('@/components/layout/TopbarSearch.vue', () => ({ default: () => null }))
vi.mock('@/composables/useNotificationBadge', () => ({ useNotificationBadge: () => ({ unreadCount: 0 }) }))
vi.mock('@/components/forum/ForumPostListCard.vue', () => ({ default: () => null }))

let teardown: () => void
afterEach(() => {
  teardown()
  vi.resetAllMocks()
})

async function mount(path: string, signedIn = true) {
  sessionStorage.clear()
  localStorage.clear()
  const stub = { render: () => null }
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: HomeView },
      { path: '/arena/weekly', name: 'arena-weekly', component: stub },
      { path: '/posts/:id', name: 'post-detail', component: stub },
      { path: '/auth', name: 'auth', component: stub },
      { path: '/notifications', component: stub },
    ],
  })
  const posts = { items: [], totalCount: 0 }
  api.getForumInit.mockResolvedValue({
    success: true,
    data: { boards: [{ id: 'tech', title: '技术' }], announcements: [], popularTags: [], posts },
  })
  api.getForumBoards.mockResolvedValue({ success: true, data: [{ id: 'tech', title: '技术' }] })
  api.getForumPopularTags.mockResolvedValue({ success: true, data: ['新标签'] })
  api.listForumPosts.mockResolvedValue({ success: true, data: posts })
  api.getForumTagSuggest.mockResolvedValue({ success: true, data: [] })
  const root = document.createElement('div')
  document.body.appendChild(root)
  const pinia = createPinia()
  const app = createApp({ render: () => [h(AppHeader), h(RouterView)] })
  app.use(pinia).use(ElementPlus)
  if (signedIn) useAuthStore(pinia).applyAuthSession('header.' + btoa('{"sub":"member"}') + '.sig')
  await router.push(path)
  app.use(router)
  app.mount(root)
  teardown = () => {
    app.unmount()
    disposePinia(pinia)
    root.remove()
  }
  await nextTick()
  const click = (name: string, selector = 'header') => {
    const button = [...document.querySelectorAll<HTMLButtonElement>(selector + ' button')]
      .find(el => el.textContent?.trim() === name)
    expect(button, name).toBeDefined()
    button!.click()
  }
  return { root, router, click }
}

const dialog = () => document.querySelector('[role=dialog][aria-label="发帖"]')
const hot = (root: HTMLElement) => root.querySelector('.filter-list button[aria-pressed=true]')?.textContent
const detail = '/posts/123'

it('首页主栏保留公开周报入口，访客不依赖侧栏公告', async () => {
  const { root, router } = await mount('/', false)
  const link = root.querySelector<HTMLAnchorElement>('.center-panel a[href="/arena/weekly"]')
  expect(link?.textContent?.trim()).toBe('图灵场周报')
  link!.click()
  await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('arena-weekly'))
})

describe.each(['/', detail])('在 %s 使用页头', path => {
  it('访客发帖跳转登录，不打开编辑器', async () => {
    const { click, router } = await mount(path, false)
    click('发帖')
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('auth'))
    expect(api.getForumTagSuggest).not.toHaveBeenCalled()
  })

  it('登录后一次点击即可发帖，重复点击不清空已输入内容', async () => {
    const { click, router } = await mount(path)
    click('发帖')
    await vi.waitFor(() => expect(dialog()?.querySelector('textarea')).toBeTruthy())
    expect(router.currentRoute.value.name).toBe('home')
    const title = dialog()!.querySelector('input[maxlength="200"]') as HTMLInputElement
    title.value = '草稿标题'
    title.dispatchEvent(new Event('input', { bubbles: true }))
    click('发帖')
    await nextTick()
    expect(title.value).toBe('草稿标题')
    expect(api.getForumTagSuggest).toHaveBeenCalledTimes(1)
    expect(api.createForumPost).not.toHaveBeenCalled()
    expect(api.createDraft).not.toHaveBeenCalled()
  })

  it('板块入口定位现有分类，选择后更新主列表', async () => {
    const { click, root } = await mount(path)
    click('板块')
    await vi.waitFor(() => expect(document.activeElement?.closest('.left-panel')).toBeTruthy())
    click('技术', '.left-panel')
    await nextTick()
    expect(api.listForumPosts).toHaveBeenCalledWith(1, 20, 'tech', undefined, undefined, undefined, undefined)
    expect(root.querySelector('.sidebar-btn[aria-pressed=true]')?.textContent).toContain('技术')
  })

  it('热门复用首页筛选，重复点击不重复获取列表', async () => {
    const { click, root } = await mount(path)
    click('热门')
    await vi.waitFor(() => expect(hot(root)).toBe('热门'))
    click('热门')
    await nextTick()
    expect(api.getForumInit).toHaveBeenCalledTimes(1)
    const main = api.listForumPosts.mock.calls.filter(([, size]) => size === 20)
    if (path === detail) {
      expect(api.getForumInit.mock.calls[0][0].sort).toBe('hot')
      expect(main).toHaveLength(0)
    } else {
      expect(main).toHaveLength(1)
      expect(main[0][5]).toBe('hot')
    }
  })
})

it('保留关键词、板块、标签与关键词优先提示', async () => {
  const { click, root } = await mount('/?q=vue&tag=router')
  click('技术', '.left-panel')
  await nextTick()
  click('热门')
  await vi.waitFor(() => expect(hot(root)).toBe('热门'))
  expect(root.textContent).toContain('搜索结果按发布时间排序')
  expect(api.listForumPosts).toHaveBeenCalledWith(1, 20, 'tech', 'vue', 'router', 'hot', undefined)
})

it('从详情页返回时取消了导航，随后回首页不会自动打开编辑器', async () => {
  const { click, router } = await mount(detail)
  const abort = router.beforeEach(() => false)
  const settled = vi.fn()
  router.afterEach(settled)
  click('发帖')
  await vi.waitFor(() => expect(settled).toHaveBeenCalled())
  abort()
  await router.push('/')
  await nextTick()
  expect(api.getForumTagSuggest).not.toHaveBeenCalled()
})

it.each(['保存草稿', '发布'])('%s 进行中禁止连点和交叉写入', async action => {
  const { click } = await mount(action === '发布' ? detail : '/')
  if (action === '发布') click('发帖')
  else click('立即发帖', '.composer-card')
  await vi.waitFor(() => expect(dialog()?.querySelector('textarea')).toBeTruthy())
  for (const field of dialog()!.querySelectorAll<HTMLInputElement>('input[maxlength="200"],textarea')) {
    field.value = '已填写的内容'
    field.dispatchEvent(new Event('input', { bubbles: true }))
  }
  api.createDraft.mockImplementation(() => new Promise(() => {}))
  api.createForumPost.mockImplementation(() => new Promise(() => {}))
  click(action, '[role=dialog]')
  click('保存草稿', '[role=dialog]')
  click('发布', '[role=dialog]')
  const publishing = action === '发布'
  const write = publishing ? api.createForumPost : api.createDraft
  expect(write).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({
    title: '已填写的内容', body: '已填写的内容', boardId: 'tech',
  }))
  expect(publishing ? api.createDraft : api.createForumPost).not.toHaveBeenCalled()
})

function holdFirstHome(router: Awaited<ReturnType<typeof mount>>['router']) {
  let release!: () => void
  const gate = new Promise<void>(resolve => { release = resolve })
  const started = vi.fn()
  const off = router.beforeResolve(to => {
    if (to.name !== 'home') return
    off()
    started()
    return gate
  })
  return { started, release }
}

it.each(['发帖', '热门', '板块'])('慢导航中的%s不能被后来主动返回首页的导航误用', async action => {
  const { click, router, root } = await mount(detail)
  const { started, release } = holdFirstHome(router)
  click(action)
  await vi.waitFor(() => expect(started).toHaveBeenCalledOnce())
  await router.push('/')
  release()
  await nextTick()
  expect(api.getForumTagSuggest).not.toHaveBeenCalled()
  expect(hot(root)).toBe('最新')
  expect(root.querySelector('.left-panel--open')).toBeNull()
})

it.each(['退出', '换号', '续期'])('跨页发帖期间%s，只允许原会话打开编辑器', async event => {
  const { click, router } = await mount(detail)
  const { started, release } = holdFirstHome(router)
  const auth = useAuthStore()
  const settled = vi.fn()
  router.afterEach(settled)
  click('发帖')
  await vi.waitFor(() => expect(started).toHaveBeenCalledOnce())
  if (event === '退出') auth.clearAuth()
  else if (event === '换号') auth.applyAuthSession('header.' + btoa('{"sub":"new"}') + '.sig')
  else auth.applyAuthSession(auth.token! + '2', true)
  release()
  await vi.waitFor(() => expect(settled).toHaveBeenCalled())
  expect(router.currentRoute.value.name).toBe('home')
  expect(api.getForumTagSuggest).toHaveBeenCalledTimes(event === '续期' ? 1 : 0)
})

const techBundle = {
  success: true,
  data: {
    boards: [{ id: 'tech', title: '技术' }], announcements: [], popularTags: ['首屏'],
    posts: { items: [], totalCount: 0 },
  },
}

it.each(['延迟', '失败'])('首屏%s时先保留输入，板块就绪后才允许发帖和保存', async state => {
  const { click } = await mount(detail)
  let finish!: (value: unknown) => void
  api.getForumInit.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  click('发帖')
  await vi.waitFor(() => expect(dialog()?.querySelector('textarea')).toBeTruthy())
  for (const field of dialog()!.querySelectorAll<HTMLInputElement>('input[maxlength="200"],textarea')) {
    field.value = '输入保留'
    field.dispatchEvent(new Event('input', { bubbles: true }))
  }
  click('发布', '[role=dialog]')
  click('保存草稿', '[role=dialog]')
  expect(api.createDraft).not.toHaveBeenCalled()
  expect(api.createForumPost).not.toHaveBeenCalled()
  if (state === '失败') {
    finish({ success: false })
    await nextTick()
    await nextTick()
    click('重试加载板块', '[role=dialog]')
  } else finish(techBundle)
  await vi.waitFor(() => expect(dialog()?.textContent).toContain('技术'))
  api.createForumPost.mockImplementation(() => new Promise(() => {}))
  click('发布', '[role=dialog]')
  expect(api.createForumPost).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({
    title: '输入保留', body: '输入保留', boardId: 'tech',
  }))
})

it('快速切换板块时旧热门标签错误不清空新结果', async () => {
  const { click, root } = await mount('/')
  let reject!: (e: Error) => void
  api.getForumPopularTags.mockReturnValueOnce(new Promise((_, fail) => { reject = fail }))
  click('技术', '.left-panel')
  await nextTick()
  click('全部', '.left-panel')
  await vi.waitFor(() => expect(root.querySelector('.right-tags')?.textContent).toContain('新标签'))
  reject(new Error('旧板块请求失败'))
  await nextTick()
  await nextTick()
  expect(root.querySelector('.right-tags')?.textContent).toContain('新标签')
})

it('手动加载板块后迟到的首屏不覆盖当前板块的标签', async () => {
  const { click, root } = await mount(detail)
  let finish!: (value: unknown) => void
  api.getForumInit.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  click('板块')
  await vi.waitFor(() => expect(root.querySelector('.left-panel--open')).toBeTruthy())
  click('重试加载板块', '.left-panel')
  await vi.waitFor(() => expect(root.querySelector('.left-panel')?.textContent).toContain('技术'))
  click('技术', '.left-panel')
  await vi.waitFor(() => expect(root.querySelector('.right-tags')?.textContent).toContain('新标签'))
  finish(techBundle)
  await nextTick()
  await nextTick()
  expect(root.querySelector('.right-tags')?.textContent).toContain('新标签')
})
