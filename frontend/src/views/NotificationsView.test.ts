import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, defineComponent, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import type { ForumNotificationItem } from '@/api/clients'
import { useAuthStore } from '@/stores/auth'
import { useNotificationBadge } from '@/composables/useNotificationBadge'
import NotificationsView from './NotificationsView.vue'

const api = vi.hoisted(() => ({
  getMe: vi.fn(),
  getForumUnreadNotificationCount: vi.fn(),
  listForumNotifications: vi.fn(),
  markAllForumNotificationsRead: vi.fn(),
  markForumNotificationCategoryRead: vi.fn(),
  markForumNotificationRead: vi.fn(),
}))
vi.mock('@/api/clients', () => api)

const react = vi.hoisted(() => vi.fn())
vi.mock('@/api/discussionReminders', () => ({ reactToReminder: react }))

const root = document.createElement('div')
const list = api.listForumNotifications
const token = (sub: string) => 'header.' + btoa(JSON.stringify({ sub })) + '.sig'
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))
const item = (id: string, type = 'ReplyToPost', read = false) => ({
  id, type, read, postId: 'thread', postTitle: '讨论 ' + id, actorDisplayName: '小李', actorId: 'user',
  replyId: type === 'ReplyToPost' ? 'reply-' + id : null, createdAtUtc: '2026-12-28T08:22:00Z',
})
const counts = { all: 26, replies: 21, inquiries: 2, rewards: 1, system: 2 }
const none = { all: 0, replies: 0, inquiries: 0, rewards: 0, system: 0 }
const result = (items: ForumNotificationItem[], unreadCounts = counts, totalCount = items.length, page = 1) => ({
  success: true, data: { items, totalCount, page, pageSize: 20, unreadCounts },
})
let cleanup: (() => void) | undefined

function delayList() {
  let finish!: (value: unknown) => void
  list.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  return finish
}

async function mount(path = '/notifications') {
  let badge!: ReturnType<typeof useNotificationBadge>
  const app = createApp({
    setup() {
      badge = useNotificationBadge()
      return () => h(RouterView)
    },
  })
  const pinia = createPinia()
  app.use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('owner'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: { render: () => null } },
      { path: '/notifications', name: 'notifications', component: NotificationsView },
      { path: '/me/inquiries', name: 'me-inquiries', component: { render: () => null } },
      { path: '/me/reports', name: 'me-reports', component: { render: () => null } },
      { path: '/posts/:id', name: 'post-detail', component: { render: () => null } },
    ],
  })
  app.directive('loading', () => {})
  for (const name of ['el-button', 'el-card', 'el-skeleton']) {
    app.component(name, defineComponent({
      props: { nativeType: { type: String, default: 'button' } },
      setup(props, { slots }) {
        return () => h(name === 'el-button' ? 'button' : 'div', { type: props.nativeType }, slots.default?.())
      },
    }))
  }
  app.component('el-switch', defineComponent({
    props: { modelValue: Boolean },
    emits: ['update:modelValue', 'change'],
    setup(props, { emit }) {
      return () => h('button', { role: 'switch', 'aria-checked': props.modelValue, onClick: () => {
        const next = !props.modelValue
        emit('update:modelValue', next)
        emit('change', next)
      } })
    },
  }))
  await router.push(path)
  app.use(router)
  document.body.append(root)
  app.mount(root)
  cleanup = () => { app.unmount(); root.remove(); disposePinia(pinia) }
  await flush()
  return { router, auth, badge }
}

function button(text: string) {
  const target = Array.from(root.querySelectorAll('button')).find(b => b.textContent?.trim() === text)
  expect(target, text).toBeDefined()
  return target!
}

function tab(label: string) {
  const target = Array.from(root.querySelectorAll<HTMLAnchorElement>('nav[aria-label="通知分类"] a'))
    .find(x => x.textContent?.trim().startsWith(label))
  expect(target, label).toBeDefined()
  return target!
}
const card = () => root.querySelector<HTMLElement>('.notification-card')!

beforeEach(() => {
  vi.resetAllMocks()
  api.getMe.mockResolvedValue({ success: true, data: { profile: null, forum: { unreadCount: 26 } } })
  api.getForumUnreadNotificationCount.mockResolvedValue({ success: false })
  list.mockResolvedValue(result([], none))
  api.markForumNotificationRead.mockResolvedValue({ success: true })
  api.markAllForumNotificationsRead.mockResolvedValue({ success: true })
  api.markForumNotificationCategoryRead.mockResolvedValue({ success: true })
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  localStorage.clear()
  sessionStorage.clear()
  vi.restoreAllMocks()
})

describe('通知中心', () => {
  it.each(['?category=legacy', '?category=', '?category=replies&category=system'])(
    '无效分类地址 %s 不扩大为全部，重新选择后恢复',
    async suffix => {
      list.mockResolvedValueOnce(result([item('ok')]))
      const { router } = await mount('/notifications' + suffix)
      expect(list).not.toHaveBeenCalled()
      expect(root.querySelector('[role="alert"]')?.textContent).toContain('通知分类无效')
      expect(root.querySelector('nav [aria-current="page"]')).toBeNull()
      expect(root.textContent).not.toContain('全部已读')
      expect(root.textContent).not.toContain('暂无通知')
      tab('回复').click()
      await flush()
      expect(router.currentRoute.value.query).toEqual({ category: 'replies' })
      expect(list).toHaveBeenCalledExactlyOnceWith(1, 20, false, 'replies')
      expect(card().textContent).toContain('讨论 ok')
      expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
    },
  )

  it.each([undefined, { all: 9 }, { ...counts, rewards: -1 }])(
    '分类计数不完整时禁止混合展示，切回全部仍能查看 (%j)',
    async unreadCounts => {
      const legacy = { items: [item('legacy')], totalCount: 1, page: 1, pageSize: 20 }
      list.mockResolvedValueOnce({ success: true, data: { ...legacy, unreadCounts } })
        .mockResolvedValueOnce({ success: true, data: legacy })
      await mount('/notifications?category=rewards')
      expect(root.querySelector('[role="alert"]')?.textContent).toContain('暂时无法读取')
      expect(root.textContent).not.toContain('讨论 legacy')
      expect(button('奖励全部已读').disabled).toBe(true)
      tab('全部').click()
      await flush()
      expect(card().textContent).toContain('讨论 legacy')
      expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
    },
  )

  it('从地址恢复筛选与页码，分类计数覆盖全部未读，切换分类保留未读筛选并回到首页', async () => {
    list.mockResolvedValueOnce(result([item('last')], counts, 21, 2))
      .mockResolvedValueOnce(result([item('ask', 'ArenaInquiry')]))
      .mockResolvedValueOnce(result([item('ask', 'ArenaInquiry')]))
    const { router } = await mount('/notifications?category=replies&unread=1&page=2')
    expect(list).toHaveBeenCalledExactlyOnceWith(2, 20, true, 'replies')
    expect(tab('全部').textContent).toContain('26')
    expect(tab('系统').textContent).toContain('2')
    expect(tab('回复').getAttribute('aria-current')).toBe('page')
    expect(root.querySelectorAll('nav [aria-current="page"]')).toHaveLength(1)
    expect(card().querySelector('time')?.dateTime).toBe(item('last').createdAtUtc)
    tab('质询').click()
    await flush()
    expect(router.currentRoute.value.query).toEqual({ category: 'inquiries', unread: '1' })
    expect(list).toHaveBeenLastCalledWith(1, 20, true, 'inquiries')
    expect(root.textContent).toContain('向你发起了公开质询')
    expect(root.textContent).not.toContain('讨论 last')
    root.querySelector<HTMLButtonElement>('[role="switch"]')!.click()
    await flush()
    expect(router.currentRoute.value.query).toEqual({ category: 'inquiries' })
    expect(list).toHaveBeenLastCalledWith(1, 20, false, 'inquiries')
    expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
  })

  it.each(['ReportAcknowledged', 'ReportResolved'])('%s 分开提供原帖和本人进度入口，点击进度只读这一条', async type => {
    list.mockResolvedValueOnce(result([{ ...item('notice', type), reportId: 'mine' }, item('other', type)]))
    const { router } = await mount('/notifications?category=system')
    expect(card().querySelector('a.notification-main')?.getAttribute('href')).toBe('/posts/thread')
    const progress = card().querySelector<HTMLAnchorElement>('a[href*="/me/reports"]')!
    expect(progress?.textContent).toBe('查看举报进度')
    progress.click()
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/me/reports?report=mine')
    expect(api.markForumNotificationRead).toHaveBeenCalledExactlyOnceWith('notice')
    expect(api.markForumNotificationCategoryRead).not.toHaveBeenCalled()
    expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
  })

  it('原帖已不可查看仍能核对进度，已读不重复写，非举报或编号无效不生成入口', async () => {
    list.mockResolvedValueOnce(result([
      { ...item('hidden', 'ReportResolved', true), linkState: 'unavailable', postTitle: '', reportId: 'ok' },
      { ...item('wrong', 'ForumWarning'), reportId: 'wrong' },
      { ...item('bad', 'ReportAcknowledged'), reportId: '..' },
      item('purged', 'ReportResolved'),
    ]))
    const { router } = await mount()
    expect(root.querySelectorAll('a[href*="/me/reports"]')).toHaveLength(1)
    expect(card().querySelector('a.notification-main')).toBeNull()
    card().querySelector<HTMLAnchorElement>('a')!.click()
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/me/reports?report=ok')
    expect(api.markForumNotificationRead).not.toHaveBeenCalled()
  })

  it('打开回复只标记这一条，保留原帖锚点，同账号续期和回执失败均不妨碍导航', async () => {
    list.mockResolvedValueOnce(result([item('one'), item('two')]))
    const { auth, router } = await mount()
    auth.applyAuthSession(token('owner') + 'renew', true)
    api.markForumNotificationRead.mockRejectedValueOnce(new Error('offline'))
    const link = card().querySelector<HTMLAnchorElement>('a')!
    expect(link?.getAttribute('href')).toBe('/posts/thread?reply=reply-one')
    link.click()
    await flush()
    expect(api.markForumNotificationRead).toHaveBeenCalledExactlyOnceWith('one')
    expect(router.currentRoute.value.fullPath).toBe('/posts/thread?reply=reply-one')
    expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
  })

  it('打开帖子后立即返回时，迟到的已读回执会更新当前分类和页头', async () => {
    const path = '/notifications?category=replies&unread=1'
    const remaining = { ...counts, all: 5, replies: 0 }
    list.mockResolvedValueOnce(result([item('before')]))
      .mockResolvedValueOnce(result([item('before')]))
      .mockResolvedValueOnce(result([], remaining))
    let finish!: () => void
    api.markForumNotificationRead.mockReturnValueOnce(new Promise(resolve => {
      finish = () => resolve({ success: true })
    }))
    const { router } = await mount(path)
    card().querySelector<HTMLAnchorElement>('a')!.click()
    await flush()
    expect(router.currentRoute.value.path).toBe('/posts/thread')
    await router.push(path)
    await flush()
    expect(card().textContent).toContain('讨论 before')
    const update = vi.fn()
    window.addEventListener('jiss-forum-notifications-changed', update)
    try {
      finish()
      await flush()
      expect(update).toHaveBeenCalledTimes(1)
      expect(list).toHaveBeenCalledTimes(3)
      expect(list).toHaveBeenLastCalledWith(1, 20, true, 'replies')
      expect(root.textContent).toContain('暂无未读回复通知')
      expect(tab('全部').textContent).toContain('5')
    } finally {
      window.removeEventListener('jiss-forum-notifications-changed', update)
    }
  })

  it.each([
    ['Ctrl 点击', 'click', { ctrlKey: true }],
    ['中键点击', 'auxclick', { button: 1 }],
  ] as const)('%s 新标签打开原帖时同步已读，当前页保持在通知列表', async (_, event, options) => {
    list.mockResolvedValueOnce(result([item('opened')])).mockResolvedValueOnce(result([], none))
    const { router } = await mount('/notifications?unread=1')
    card().querySelector<HTMLAnchorElement>('a')!.dispatchEvent(
      new MouseEvent(event, { bubbles: true, cancelable: true, ...options }),
    )
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/notifications?unread=1')
    expect(api.markForumNotificationRead).toHaveBeenCalledExactlyOnceWith('opened')
    expect(list).toHaveBeenCalledTimes(2)
    expect(root.textContent).toContain('暂无未读通知')
  })

  it('换账号后收到旧的已读回执，不刷新新身份的列表或页头', async () => {
    list.mockResolvedValueOnce(result([item('old')]))
    let finish!: () => void
    api.markForumNotificationRead.mockReturnValueOnce(new Promise(resolve => {
      finish = () => resolve({ success: true })
    }))
    const { auth } = await mount()
    const update = vi.fn()
    window.addEventListener('jiss-forum-notifications-changed', update)
    try {
      button('标为已读').click()
      auth.applyAuthSession(token('other'))
      finish()
      await flush()
      expect(api.markForumNotificationRead).toHaveBeenCalledExactlyOnceWith('old')
      expect(list).toHaveBeenCalledTimes(1)
      expect(root.textContent).not.toContain('讨论 old')
      expect(update).not.toHaveBeenCalled()
    } finally {
      window.removeEventListener('jiss-forum-notifications-changed', update)
    }
  })

  it('单条操作失败不假装成功，未读末页在重试成功后退回有效页', async () => {
    const fewer = { ...counts, all: 25, replies: 20 }
    list.mockResolvedValueOnce(result([item('last')], counts, 21, 2))
      .mockResolvedValueOnce(result([], fewer, 20, 2))
      .mockResolvedValueOnce(result([item('earlier')], fewer, 20))
    const { router } = await mount('/notifications?category=replies&unread=1&page=2')
    api.markForumNotificationRead.mockRejectedValueOnce(new Error('database details'))
    button('标为已读').click()
    await flush()
    expect(card().classList.contains('is-unread')).toBe(true)
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('已读')
    expect(root.textContent).not.toContain('database details')
    button('标为已读').click()
    await flush()
    expect(list.mock.calls).toEqual([[2, 20, true, 'replies'], [2, 20, true, 'replies'], [1, 20, true, 'replies']])
    expect(router.currentRoute.value.query).toEqual({ category: 'replies', unread: '1' })
    expect(root.textContent).toContain('讨论 earlier')
    expect(root.textContent).not.toContain('讨论 last')
    expect(tab('全部').textContent).toContain('25')
    expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
  })

  it('按类已读只提交一次并更新计数，只有全部页面的主动操作才会全部已读', async () => {
    list.mockResolvedValueOnce(result([item('warning', 'ForumWarning')]))
      .mockResolvedValueOnce(result([], { ...counts, system: 0, all: 24 }))
      .mockResolvedValueOnce(result([item('another')], { ...counts, system: 0, all: 24 }))
    let complete!: () => void
    api.markForumNotificationCategoryRead.mockReturnValueOnce(new Promise(resolve => {
      complete = () => resolve({ success: true })
    }))
    await mount('/notifications?category=system&unread=1')
    const bulk = button('系统全部已读')
    bulk.click()
    bulk.click()
    await flush()
    expect(api.markForumNotificationCategoryRead).toHaveBeenCalledExactlyOnceWith('system')
    expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
    expect(root.textContent).toContain('社区违规警告')
    complete()
    await flush()
    expect(button('系统全部已读').disabled).toBe(true)
    expect(root.textContent).toContain('暂无未读')
    expect(tab('全部').textContent).toContain('24')
    tab('全部').click()
    await flush()
    button('全部已读').click()
    await flush()
    expect(api.markAllForumNotificationsRead).toHaveBeenCalledTimes(1)
    expect(button('全部已读').disabled).toBe(true)
  })

  it('已撤回的回复只回原帖，不再跳到消失的楼层。原帖不可见时只允许已读', async () => {
    list.mockResolvedValueOnce(result([
      { ...item('gone'), linkState: 'postOnly' },
      { ...item('hidden', 'ArenaInquiry'), linkState: 'unavailable' },
    ])).mockResolvedValueOnce(result([], none))
    const { router } = await mount()
    const [removed, hidden] = root.querySelectorAll('.notification-card')
    expect(removed.textContent).toContain('原回复已不可查看')
    expect(removed.querySelector('a')?.getAttribute('href')).toBe('/posts/thread')
    expect(hidden.textContent).toContain('原帖暂不可查看')
    expect(hidden.querySelector('a')).toBeNull()
    const read = Array.from(hidden.querySelectorAll('button')).find(b => b.textContent?.trim() === '标为已读')
    read!.click()
    await flush()
    expect(router.currentRoute.value.path).toBe('/notifications')
    expect(api.markForumNotificationRead).toHaveBeenCalledExactlyOnceWith('hidden')
    expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
  })

  it('重新显示标签时刷新当前分类，离开后不再请求，未读变化不影响其他账号', async () => {
    list.mockResolvedValueOnce(result([item('stale')])).mockResolvedValueOnce(result([], none))
    const { router } = await mount('/notifications?category=replies&unread=1')
    const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden')
    document.dispatchEvent(new Event('visibilitychange'))
    await flush()
    expect(list).toHaveBeenCalledTimes(1)
    visibility.mockReturnValue('visible')
    document.dispatchEvent(new Event('visibilitychange'))
    await flush()
    expect(list).toHaveBeenCalledTimes(2)
    expect(list).toHaveBeenLastCalledWith(1, 20, true, 'replies')
    expect(root.textContent).toContain('暂无未读回复通知')
    await router.replace('/')
    document.dispatchEvent(new Event('visibilitychange'))
    await flush()
    expect(list).toHaveBeenCalledTimes(2)
    expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
  })

  it('新分类优先，迟到的旧页无法复原旧数据，切换账号后清空', async () => {
    const older = delayList()
    list.mockResolvedValueOnce(result([item('right')]))
    const later = delayList()
    const { router, auth } = await mount()
    await router.replace('/notifications?category=replies')
    await flush()
    older(result([item('obsolete')]))
    await flush()
    expect(root.textContent).toContain('讨论 right')
    expect(root.textContent).not.toContain('obsolete')
    button('刷新').click()
    await nextTick()
    auth.applyAuthSession(token('next'))
    await nextTick()
    expect(root.textContent).not.toContain('讨论 right')
    later(result([item('late')]))
    await flush()
    expect(root.textContent).not.toContain('讨论 late')
    expect(list).toHaveBeenCalledTimes(3)
  })

  it('手动刷新直接更新页头，早先发起的轮询不能覆盖新列表的总数', async () => {
    list.mockResolvedValueOnce(result([item('last')]))
      .mockResolvedValueOnce(result([], none))
    const { badge } = await mount('/notifications?category=replies')
    expect(badge.unreadCount.value).toBe(26)
    let finish!: () => void
    api.getForumUnreadNotificationCount.mockReturnValueOnce(new Promise(resolve => {
      finish = () => resolve({ success: true, data: { count: 19 } })
    }))
    badge.refresh()
    button('刷新').click()
    await flush()
    expect(tab('全部').querySelector('.count')).toBeNull()
    expect(badge.unreadCount.value).toBe(0)
    finish()
    await flush()
    expect(badge.unreadCount.value).toBe(0)
    expect(api.getForumUnreadNotificationCount).toHaveBeenCalledTimes(1)
    expect(api.getMe).toHaveBeenCalledTimes(1)
  })

  it('轮询更新后，更早开始的分类请求只更新列表，不回退页头', async () => {
    const earlier = delayList()
    const { badge } = await mount()
    api.getForumUnreadNotificationCount.mockResolvedValueOnce({ success: true, data: { count: 8 } })
    badge.refresh()
    await flush()
    expect(badge.unreadCount.value).toBe(8)
    earlier(result([item('old')]))
    await flush()
    expect(card().textContent).toContain('讨论 old')
    expect(badge.unreadCount.value).toBe(8)
  })

  it('从第二页回到第一页只展示该页，刷新丢弃失效数据', async () => {
    list.mockResolvedValueOnce(result([item('second')], counts, 21, 2))
      .mockResolvedValueOnce(result([item('first')], counts, 21))
      .mockResolvedValueOnce(result([], none))
    await mount('/notifications?page=2')
    button('上一页').click()
    await flush()
    expect(card().textContent).toContain('讨论 first')
    expect(root.textContent).not.toContain('讨论 second')
    button('刷新').click()
    await flush()
    expect(root.querySelectorAll('.notification-card')).toHaveLength(0)
    expect(root.textContent).toContain('暂无通知')
  })

  it('读取失败可在同类重试，不把错误当成空列表，也不会意外清空分类', async () => {
    list.mockRejectedValueOnce(new Error('private details')).mockResolvedValueOnce(result([item('gift', 'ArenaRevealHit')]))
    await mount('/notifications?category=rewards')
    expect(root.textContent).not.toContain('暂无')
    expect(root.textContent).not.toContain('private details')
    expect(root.querySelector('[role="alert"]')).not.toBeNull()
    button('重试').click()
    await flush()
    expect(list.mock.calls).toEqual([[1, 20, false, 'rewards'], [1, 20, false, 'rewards']])
    expect(root.textContent).toContain('你在本轮指认中命中')
    api.markForumNotificationCategoryRead.mockResolvedValueOnce({ success: false })
    button('奖励全部已读').click()
    await flush()
    expect(root.querySelector('[role="alert"]')).not.toBeNull()
    expect(card().classList.contains('is-unread')).toBe(true)
    expect(api.markAllForumNotificationsRead).not.toHaveBeenCalled()
  })
})

describe('通知中的交流提醒', () => {
  const reminder = (fields: Partial<NonNullable<ForumNotificationItem['reminder']>> = {}): ForumNotificationItem => ({
    ...item('private', 'DiscussionReminder'), actorId: '', actorDisplayName: '系统', replyId: 'answer',
    reminder: { kind: 'personal_attack', status: 'active', contentState: 'current', ...fields },
  })
  const radio = () => root.querySelector<HTMLInputElement>('input[value="quotation"]')!

  it('回复原文可跳转，反馈后仍能选择复核理由，提交后展示进度并同步未读数', async () => {
    list.mockResolvedValueOnce(result([reminder()]))
      .mockResolvedValueOnce(result([{ ...reminder({ feedback: 'unhelpful' }), read: true }], none))
      .mockResolvedValueOnce(result([{ ...reminder({ feedback: 'unhelpful', status: 'requested', reviewReason: 'quotation' }), read: true }], none))
    react.mockResolvedValueOnce({ success: true, data: { feedback: 'unhelpful', status: 'active' } })
      .mockResolvedValueOnce({ success: true, data: { reviewReason: 'quotation', status: 'requested' } })
    const { badge } = await mount('/notifications?category=system')
    expect(card().textContent).toContain('交流提醒')
    expect(card().textContent).toContain('围绕观点')
    expect(card().textContent).toContain('不计入账号处罚')
    expect(card().textContent).not.toContain('社区违规警告')
    expect(card().querySelector('a')?.getAttribute('href')).toBe('/posts/thread?reply=answer')
    expect(card().querySelector('a button')).toBeNull()
    button('没帮助').click()
    await flush()
    expect(react).toHaveBeenCalledWith('private', { type: 'feedback', value: 'unhelpful' })
    expect(api.markForumNotificationRead).not.toHaveBeenCalled()
    expect(badge.unreadCount.value).toBe(0)
    expect(card().textContent).toContain('已反馈')
    expect(card().textContent).not.toContain('有帮助')
    button('申请复核').click()
    await nextTick()
    expect(button('提交复核').disabled).toBe(true)
    radio().click()
    await nextTick()
    button('取消').click()
    await nextTick()
    expect(radio()).toBeNull()
    button('申请复核').click()
    await nextTick()
    expect(button('提交复核').disabled).toBe(true)
    radio().click()
    await nextTick()
    button('提交复核').click()
    await flush()
    expect(react).toHaveBeenLastCalledWith('private', { type: 'request-review', reason: 'quotation' })
    expect(card().textContent).toContain('等待复核')
    expect(card().textContent).toContain('引用他人的话')
    expect(card().textContent).not.toContain('申请复核')
    expect(list).toHaveBeenCalledTimes(3)
  })

  it('旧文失效仍能申请复核，网络错误保留选择，冲突刷新后显示已撤销', async () => {
    const old = { ...reminder({ contentState: 'changed', kind: 'heated_language' }), linkState: 'unavailable' as const }
    list.mockResolvedValueOnce(result([old])).mockResolvedValueOnce(result([reminder({ status: 'withdrawn' })]))
    react.mockRejectedValueOnce(new Error('secret debug text')).mockResolvedValueOnce({ success: false, code: 'REMINDER_CHANGED' })
    await mount('/notifications')
    expect(card().querySelector('a')).toBeNull()
    expect(card().textContent).toContain('原文已修改')
    expect(card().textContent).toContain('过激')
    button('申请复核').click()
    await nextTick()
    radio().click()
    await nextTick()
    button('提交复核').click()
    await flush()
    expect(card().querySelector('[role="alert"]')?.textContent).toContain('重试')
    expect(root.textContent).not.toContain('secret debug text')
    expect(radio().checked).toBe(true)
    button('提交复核').click()
    await flush()
    expect(root.textContent).toContain('状态已变化')
    expect(card().textContent).toContain('已撤销')
    expect(card().textContent).not.toContain('申请复核')
    expect(card().textContent).not.toContain('围绕观点')
  })

  it('结果保留处置经过，撤销后不再展示过期指引或操作', async () => {
    const outcome = { ...reminder({ outcome: 'upheld', status: 'withdrawn' }), type: 'DiscussionReminderResult' }
    list.mockResolvedValueOnce(result([outcome]))
    await mount()
    expect(card().textContent).toContain('复核')
    expect(card().textContent).toContain('维持')
    expect(card().textContent).toContain('已撤销')
    expect(card().textContent).not.toContain('申请复核')
    expect(card().textContent).not.toContain('有帮助')
    expect(card().textContent).toContain('不计入账号处罚')
  })

  it('只看未读时反馈成功后提供独立回执并移除已读提醒', async () => {
    list.mockResolvedValueOnce(result([reminder()])).mockResolvedValueOnce(result([], none))
    react.mockResolvedValueOnce({ success: true, data: { feedback: 'helpful', status: 'active' } })
    await mount('/notifications?category=system&unread=1')
    button('有帮助').click()
    await flush()
    expect(card()).toBeNull()
    expect(root.textContent).toContain('反馈已提交')
    expect(root.textContent).toContain('暂无未读系统通知')
  })

  it('提交时禁止重复操作，切换账号后迟到响应不能刷新或提示新账号', async () => {
    let finish!: (response: unknown) => void
    list.mockResolvedValueOnce(result([reminder()]))
    react.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
    const { auth } = await mount()
    const help = button('有帮助')
    help.click()
    help.click()
    await nextTick()
    expect(react).toHaveBeenCalledTimes(1)
    expect(button('申请复核').disabled).toBe(true)
    expect(button('全部已读').disabled).toBe(true)
    auth.applyAuthSession(token('someone-else'))
    await flush()
    finish({ success: true, data: { feedback: 'helpful', status: 'active' } })
    await flush()
    expect(list).toHaveBeenCalledTimes(1)
    expect(card()).toBeNull()
    expect(root.textContent).not.toContain('反馈已提交')
  })
})
