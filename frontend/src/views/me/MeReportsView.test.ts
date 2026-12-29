import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, defineComponent, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import MeReportsView from './MeReportsView.vue'

const api = vi.hoisted(() => ({ listMyForumReports: vi.fn(), getMyForumReport: vi.fn() }))
vi.mock('@/api/clients', () => api)

const list = api.listMyForumReports
const detail = api.getMyForumReport
const root = document.createElement('div')
const token = (sub: string) => 'header.' + btoa(JSON.stringify({ sub })) + '.sig'
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))
const row = (id: string, status = 'pending') => ({
  id, status, targetType: 'post', postId: 'p-' + id, postTitle: '讨论' + id,
  createdAtUtc: '2026-12-01T04:00:00Z',
  ...(status === 'processing' ? { acknowledgedAtUtc: '2026-12-02T05:00:00Z' } : {}),
})
const ok = (data: unknown) => ({ success: true, data })
const page = (items: unknown[], counts = { pending: items.length, processing: 0, closed: 0 },
  current = 1, totalCount = counts.pending + counts.processing + counts.closed) => ok({
  items, counts: { ...counts, all: counts.pending + counts.processing + counts.closed },
  totalCount, page: current, pageSize: 20,
})
const text = () => root.textContent || ''
const action = (label: string) => {
  const target = Array.from(root.querySelectorAll<HTMLElement>('button, a'))
    .find(el => (el.getAttribute('aria-label') ?? el.textContent?.trim()) === label)
  expect(target, label).toBeDefined()
  return target!
}
const links = () => Array.from(root.querySelectorAll('a')).map(a => a.getAttribute('href'))
function delayed(mock: ReturnType<typeof vi.fn>) {
  let resolve!: (value: unknown) => void
  mock.mockReturnValueOnce(new Promise(yes => { resolve = yes }))
  return resolve
}
let cleanup: (() => void) | undefined
async function mount(query = '') {
  const pinia = createPinia()
  const app = createApp({ render: () => h(RouterView) })
  app.use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('owner'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/me/reports', name: 'me-reports', component: MeReportsView },
      { path: '/posts/:id', name: 'post-detail', component: { render: () => null } },
    ],
  })
  app.component('el-button', defineComponent({
    setup(_, { slots }) { return () => h('button', slots.default?.()) },
  }))
  await router.push('/me/reports' + query)
  app.use(router)
  app.mount(root)
  cleanup = () => { app.unmount(); disposePinia(pinia) }
  await flush()
  return { router, auth }
}

beforeEach(() => {
  vi.resetAllMocks()
  list.mockResolvedValue(page([]))
  detail.mockImplementation(async (id: string) => ok({ ...row(id), reason: '说明' + id }))
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  vi.restoreAllMocks()
  sessionStorage.clear()
  localStorage.clear()
})

describe('本人举报列表', () => {
  it('分别显示进度与全范围数量，不展示说明和内部字段，列表不会预取详情', async () => {
    list.mockResolvedValue(page([
      { ...row('A'), reason: '本人说明', handledBySub: 'secret', actorId: 'secret' },
      row('B', 'processing'), row('C', 'resolved'),
      { ...row('D', 'rejected'), targetType: 'reply', postId: undefined, postTitle: undefined },
    ], { pending: 1, processing: 1, closed: 2 }))
    await mount()
    expect(list).toHaveBeenCalledWith(1, 20, 'all')
    expect(detail).not.toHaveBeenCalled()
    const nav = root.querySelector('nav[aria-label="举报状态"]')!
    expect(nav.textContent?.replace(/\s/g, '')).toBe('全部4待受理1处理中1已结案2')
    expect(nav.querySelectorAll('[aria-current="page"]')).toHaveLength(1)
    for (const part of ['讨论A', '讨论B', '已处理', '已驳回', '回复暂不可查看']) expect(text()).toContain(part)
    expect(text()).not.toMatch(/本人说明|secret/)
    expect(links().filter(l => l?.includes('report='))).toHaveLength(4)
    expect(root.querySelectorAll('time').length).toBeGreaterThanOrEqual(4)
  })

  it('筛选重置页码，翻页进详情，浏览器后退和返回列表都能恢复原页', async () => {
    const counts = { pending: 2, processing: 21, closed: 0 }
    list.mockImplementation(async (n, _size, filter) => {
      const total = filter === 'all' ? 23 : 21
      const entries = n === 2 ? [row('R', 'processing')] : Array.from({ length: 20 }, (_, i) => row('R' + i, 'processing'))
      if (n === 2 && filter === 'all') entries.push(row('A'), row('B'))
      return page(entries, counts, n, total)
    })
    const { router } = await mount('?page=2')
    action('处理中').click()
    await flush()
    expect(router.currentRoute.value.query).toEqual({ status: 'processing' })
    expect(list).toHaveBeenLastCalledWith(1, 20, 'processing')
    action('下一页').click()
    await flush()
    expect(list).toHaveBeenLastCalledWith(2, 20, 'processing')
    const original = router.currentRoute.value.fullPath
    const open = async () => {
      root.querySelector<HTMLAnchorElement>('a[href*="report=R"]')!.click()
      await flush()
      expect(detail).toHaveBeenLastCalledWith('R')
      expect(text()).toContain('说明R')
      expect(router.currentRoute.value.query).toEqual({ page: '2', status: 'processing', report: 'R' })
    }
    await open()
    router.back()
    await flush()
    expect(router.currentRoute.value.fullPath).toBe(original)
    await open()
    action('返回举报列表').click()
    await flush()
    expect(router.currentRoute.value.fullPath).toBe(original)
    action('上一页').click()
    await flush()
    expect(router.currentRoute.value.query).toEqual({ status: 'processing' })
  })

  it('结案记录清理后修正页码并保留筛选，不显示短暂的假空态', async () => {
    const counts = { pending: 33, processing: 1, closed: 1 }
    list.mockResolvedValueOnce(page([], counts, 3, 1)).mockResolvedValueOnce(page([row('A', 'resolved')], counts, 1, 1))
    const { router } = await mount('?status=closed&page=3')
    expect(router.currentRoute.value.query).toEqual({ status: 'closed' })
    expect(list).toHaveBeenLastCalledWith(1, 20, 'closed')
    expect(text()).toContain('讨论A')
  })

  it('区分全部为空和当前条件为空', async () => {
    const { router } = await mount()
    expect(text()).toContain('还没有举报记录')
    list.mockResolvedValue(page([], { pending: 2, processing: 0, closed: 0 }, 1, 0))
    await router.push('?status=closed')
    await flush()
    expect(text()).toContain('暂无已结案的举报')
    action('全部').click()
    await flush()
    expect(list).toHaveBeenLastCalledWith(1, 20, 'all')
  })

  it.each(['?status=other', '?status', '?status=', '?status=pending&status=closed', '?page=0',
    '?page=1.2', '?page=900000000', '?page=2&page=1', '?report=', '?report=..', '?report=r%2F2',
    '?report=one&report=two', '?status=bad&report=one'])('无效地址不查询或扩大范围 %s', async query => {
    const { router } = await mount(query)
    expect(list).not.toHaveBeenCalled()
    expect(detail).not.toHaveBeenCalled()
    expect(text()).toContain('地址无效')
    action('返回举报列表').click()
    await flush()
    expect(router.currentRoute.value.query).toEqual({})
    expect(list).toHaveBeenCalledWith(1, 20, 'all')
  })

  it('服务错误、计数错误和不匹配的阶段均可重试，避免显示误导性内容', async () => {
    list.mockRejectedValueOnce(new Error('internal'))
      .mockResolvedValueOnce(page([row('bad')], { pending: 0, processing: 0, closed: 1 }, 1, 1))
      .mockResolvedValueOnce(page([row('bad', 'resolved')], { pending: 0, processing: 0, closed: 2 }, 1, 1))
      .mockResolvedValueOnce(page([row('Z', 'rejected')], { pending: 0, processing: 0, closed: 1 }))
    await mount('?status=closed')
    for (let i = 0; i < 3; i++) {
      expect(root.querySelector('[role="alert"]')).toBeTruthy()
      expect(text()).not.toMatch(/internal|讨论bad|暂无/)
      action('重试').click()
      await flush()
    }
    expect(text()).toContain('讨论Z')
  })
})

describe('本人举报详情', () => {
  it('直接进入已处理的回复，区分说明与状态，只定位到服务端返回的楼层', async () => {
    detail.mockResolvedValue(ok({
      ...row('R', 'resolved'), acknowledgedAtUtc: '2026-12-02T05:00:00Z', handledAtUtc: '2026-12-03T06:00:00Z',
      targetType: 'reply', replyId: 'floor', reason: '<img src=x>\n仅给管理员的说明', resolutionCode: 'internal',
    }))
    const { router } = await mount('?report=R')
    expect(list).not.toHaveBeenCalled()
    expect(detail).toHaveBeenCalledWith('R')
    expect(text()).toContain('<img src=x>')
    expect(root.querySelector('img')).toBeNull()
    expect(text()).not.toContain('internal')
    expect(links()).toContain('/posts/p-R?reply=floor')
    const timeline = root.querySelector('ol')!
    expect(timeline.textContent).toMatch(/已提交.*已受理.*已处理/)
    expect(timeline.querySelectorAll('time')).toHaveLength(3)
    expect([router.currentRoute.value.fullPath, JSON.stringify(localStorage), JSON.stringify(sessionStorage)].join(''))
      .not.toContain('仅给管理员的说明')
  })

  it('没有受理和结案时间的旧结案不补造时间，缺失的内容不可跳转', async () => {
    detail.mockResolvedValue(ok({ ...row('old', 'rejected'), postId: undefined, postTitle: undefined }))
    await mount('?report=old')
    expect(text()).toContain('已驳回')
    expect(text()).toContain('未填写说明')
    expect(text()).toContain('帖子暂不可查看')
    expect(text()).not.toContain('已受理')
    expect(links().some(l => l?.startsWith('/posts/'))).toBe(false)
    expect(root.querySelectorAll('time')).toHaveLength(1)
  })

  it('未提供完整定位信息的回复既不展示标题也不跳转', async () => {
    detail.mockResolvedValue(ok({ ...row('incomplete'), targetType: 'reply', postTitle: '不应显示' }))
    await mount('?report=incomplete')
    expect(text()).not.toContain('不应显示')
    expect(links().some(l => l?.startsWith('/posts/'))).toBe(false)
  })

  it('详情切换时清除旧内容，记录消失时给出统一返回入口', async () => {
    const { router } = await mount('?report=ok')
    expect(text()).toContain('说明ok')
    const finish = delayed(detail)
    await router.push('?status=pending&report=lost')
    await nextTick()
    expect(text()).not.toContain('说明ok')
    finish({ success: false, code: 'REPORT_NOT_FOUND', message: 'secret' })
    await flush()
    expect(text()).toContain('举报记录不可用')
    expect(text()).not.toMatch(/secret|说明ok|重试/)
    action('返回举报列表').click()
    await flush()
    expect(list).toHaveBeenLastCalledWith(1, 20, 'pending')
  })

  it('详情拒绝不匹配的编号和网络错误，手动重试相同对象', async () => {
    detail.mockResolvedValueOnce(ok({ ...row('other'), reason: 'secret' })).mockRejectedValueOnce(new Error('secret'))
    await mount('?report=mine')
    for (let i = 0; i < 2; i++) {
      expect(text()).not.toContain('secret')
      action('重试').click()
      await flush()
    }
    expect(text()).toContain('说明mine')
    expect(detail).toHaveBeenCalledTimes(3)
  })

  it('刷新和切回标签时更新真实进度，最后响应胜出，卸载后不再刷新', async () => {
    const { router } = await mount('?report=r')
    const old = delayed(detail)
    action('刷新').click()
    await flush()
    detail.mockResolvedValueOnce(ok(row('r', 'processing')))
    const state = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden')
    document.dispatchEvent(new Event('visibilitychange'))
    expect(detail).toHaveBeenCalledTimes(2)
    state.mockReturnValue('visible')
    document.dispatchEvent(new Event('visibilitychange'))
    await flush()
    old(ok(row('r', 'resolved')))
    await flush()
    expect(text()).toContain('处理中')
    expect(text()).not.toContain('已处理')
    await router.push('/posts/p')
    await flush()
    document.dispatchEvent(new Event('visibilitychange'))
    expect(detail).toHaveBeenCalledTimes(3)
  })

  it('跨筛选、列表和详情的迟到结果不覆盖已选记录', async () => {
    const old = delayed(list)
    const { router } = await mount()
    const pending = delayed(detail)
    await router.push('?report=old')
    await router.push('?report=new')
    old(page([row('old')]))
    pending(ok({ ...row('old'), reason: '旧说明' }))
    await flush()
    expect(text()).toContain('说明new')
    expect(text()).not.toMatch(/旧说明|讨论old/)
  })

  it('续签不打断当前页，同人重新登录重新核对，跨账号即刻清空并忽略旧回包', async () => {
    const { auth } = await mount('?report=r')
    auth.applyAuthSession(token('owner'), true)
    await flush()
    expect(detail).toHaveBeenCalledOnce()
    const late = delayed(detail)
    auth.applyAuthSession(token('owner'))
    await nextTick()
    expect(detail).toHaveBeenCalledTimes(2)
    expect(text()).not.toContain('说明r')
    auth.applyAuthSession(token('other'))
    late(ok({ ...row('r'), reason: '旧账号' }))
    await flush()
    expect(text()).not.toMatch(/旧账号|说明r|讨论r/)
    expect(detail).toHaveBeenCalledTimes(2)
  })

  it('换账号后已展示的本人说明也立即移除', async () => {
    const { auth } = await mount('?report=r')
    expect(text()).toContain('说明r')
    auth.applyAuthSession(token('new-user'))
    await nextTick()
    expect(text()).not.toContain('说明r')
  })
})
