import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import MeInquiriesView from './MeInquiriesView.vue'

const list = vi.hoisted(() => vi.fn())
vi.mock('@/api/arena', () => ({ listReceivedInquiries: list }))
const now = Date.parse('2026-12-29T02:00:00Z')
const token = (sub: string) => 'x.' + btoa(JSON.stringify({ sub })) + '.sig'
const item = (postId: string, status = 'open', seconds = 1800) => ({
  postId, status, question: '问题 ' + postId, respondByUtc: new Date(now + seconds * 1000).toISOString(),
})
const ok = (items: ReturnType<typeof item>[], nextCursor?: string) => ({
  success: true, data: { items, nextCursor, asOfUtc: new Date(now).toISOString() },
})
const root = document.createElement('div')
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))
let cleanup: (() => void) | undefined

function defer() {
  let resolve!: (v: unknown) => void
  list.mockReturnValueOnce(new Promise(yes => { resolve = yes }))
  return resolve
}

async function mount(path = '/me/inquiries') {
  const pinia = createPinia()
  const app = createApp({ render: () => h(RouterView) })
  app.use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('viewer'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/me/inquiries', name: 'me-inquiries', component: MeInquiriesView },
      { path: '/posts/:id', name: 'post-detail', component: { render: () => null } },
    ],
  })
  app.component('el-button', (_, { slots }) => h('button', slots.default?.()))
  await router.push(path)
  app.use(router)
  app.mount(root)
  cleanup = () => { app.unmount(); disposePinia(pinia) }
  await flush()
  return { auth, router }
}

function control(text: string) {
  const el = Array.from(root.querySelectorAll<HTMLElement>('button, a')).find(x => x.textContent?.trim() === text)
  expect(el, text).toBeDefined()
  return el!
}

beforeEach(() => {
  vi.resetAllMocks()
  list.mockResolvedValue(ok([]))
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  vi.useRealTimers()
  vi.restoreAllMocks()
  sessionStorage.clear()
  localStorage.clear()
})

describe('收到的质询', () => {
  it('展示真实问题和截止时间，仅可回应项直达原帖回复框，不把收件人带入地址', async () => {
    // 断言的是整 30 分钟的服务端快照，校时和首次渲染之间不能跨过该整分边界。
    vi.spyOn(Date, 'now').mockReturnValue(now + 86_400_000)
    list.mockResolvedValueOnce(ok([item('first'), item('queued', 'reviewing'), item('held', 'locked')]))
    const { router } = await mount()
    expect(list).toHaveBeenCalledExactlyOnceWith('active', undefined)
    expect(root.querySelector('h1')?.textContent).toContain('收到的质询')
    expect(root.querySelectorAll('li')).toHaveLength(3)
    expect(root.querySelector('time')?.dateTime).toBe(item('first').respondByUtc)
    expect(root.textContent).toContain('问题 first')
    expect(root.textContent).toContain('剩余 30 分钟')
    expect(root.textContent).toContain('回复待审')
    expect(root.textContent).toContain('已锁定')
    expect(root.querySelectorAll('li a[href*="#reply"]')).toHaveLength(1)
    expect(root.innerHTML).not.toContain('viewer')
    control('去回复').click()
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/posts/first#reply')
  })

  it('进行中为空时解释入口，支持按已回应和已到期筛选，历史只可查看', async () => {
    list.mockResolvedValueOnce(ok([])).mockResolvedValueOnce(ok([item('done', 'answered')]))
      .mockResolvedValueOnce(ok([item('last', 'expired', -20)]))
    const { router } = await mount()
    expect(root.textContent).toContain('暂无进行中的质询')
    control('已回应').click()
    await flush()
    expect(router.currentRoute.value.query.scope).toBe('answered')
    expect(root.textContent).toContain('问题 done')
    expect(root.textContent).not.toContain('去回复')
    control('已到期').click()
    await flush()
    expect(root.textContent).toContain('问题 last')
    expect(root.textContent).not.toContain('问题 done')
    expect(root.textContent).not.toContain('去回复')
    expect(list.mock.calls).toEqual([['active', undefined], ['answered', undefined], ['expired', undefined]])
    expect(control('查看原帖').getAttribute('href')).toBe('/posts/last')
  })

  it('到期时区分按时提交但待审的回复，仍可回看原帖', async () => {
    list.mockResolvedValueOnce(ok([item('in-review', 'reviewing', -10), item('late', 'expired', -20)]))
    await mount('/me/inquiries?scope=expired')
    const rows = root.querySelectorAll('li')
    expect(rows).toHaveLength(2)
    expect(rows[0].textContent).toContain('按时提交，回复待审')
    expect(rows[0].querySelector('a')?.getAttribute('href')).toBe('/posts/in-review')
    expect(rows[1].textContent).not.toContain('按时提交')
    expect(root.textContent).not.toContain('去回复')
  })

  it('追加失败保留首屏，重试沿用游标，刷新从头读取且去掉已隐藏的帖子', async () => {
    list.mockResolvedValueOnce(ok([item('first')], 'first')).mockRejectedValueOnce(new Error('not public'))
      .mockResolvedValueOnce(ok([item('second')])).mockResolvedValueOnce(ok([item('second')]))
    await mount()
    control('加载更多').click()
    await flush()
    expect(root.textContent).toContain('问题 first')
    expect(root.textContent).not.toContain('not public')
    control('重试').click()
    await flush()
    expect(root.querySelectorAll('li')).toHaveLength(2)
    expect(root.textContent).not.toContain('加载更多')
    control('刷新').click()
    await flush()
    expect(root.textContent).not.toContain('问题 first')
    expect(list.mock.calls).toEqual([['active', undefined], ['active', 'first'], ['active', 'first'], ['active', undefined]])
  })

  it('翻页时原帖被隐藏会撤下旧页并从头取回当前分类，恢复失败也不重复提交旧游标', async () => {
    list.mockResolvedValueOnce(ok([item('deleted', 'answered')], 'deleted'))
      .mockResolvedValueOnce({ success: false, code: 'INVALID_INQUIRY_PAGE' })
      .mockRejectedValueOnce(new Error('unavailable'))
      .mockResolvedValueOnce(ok([item('available', 'answered')]))
    await mount('/me/inquiries?scope=answered')
    control('加载更多').click()
    await flush()
    expect(root.textContent).not.toContain('问题 deleted')
    expect(root.textContent).toContain('暂时无法读取')
    control('重试').click()
    await flush()
    expect(root.textContent).toContain('问题 available')
    expect(list.mock.calls).toEqual([
      ['answered', undefined], ['answered', 'deleted'], ['answered', undefined], ['answered', undefined],
    ])
  })

  it('只自动重新定位一次，不能因分页持续失效循环请求', async () => {
    list.mockResolvedValueOnce(ok([item('old')], 'old'))
      .mockResolvedValue({ success: false, code: 'INVALID_INQUIRY_PAGE' })
    await mount()
    control('加载更多').click()
    await flush()
    expect(root.textContent).not.toContain('问题 old')
    expect(list.mock.calls).toEqual([['active', undefined], ['active', 'old'], ['active', undefined]])
    expect(root.textContent).toContain('重试')
  })

  it('服务异常或无效时间不显示为空列表，重试同一分类', async () => {
    list.mockResolvedValueOnce({ success: false }).mockResolvedValueOnce(ok([{ ...item('old'), respondByUtc: 'x' }]))
    await mount('/me/inquiries?scope=answered')
    expect(root.textContent).not.toContain('暂无')
    control('重试').click()
    await flush()
    expect(root.textContent).not.toContain('Invalid Date')
    control('重试').click()
    await flush()
    expect(root.textContent).toContain('暂无已回应的质询')
    expect(list.mock.calls).toEqual(Array.from({ length: 3 }, () => ['answered', undefined]))
  })

  it('切换分类后旧请求与其他身份的迟到请求均不得显示', async () => {
    const active = defer()
    list.mockResolvedValueOnce(ok([item('mine', 'answered')], 'mine'))
    const more = defer()
    const { auth, router } = await mount()
    await router.push('/me/inquiries?scope=answered')
    await flush()
    active(ok([item('old-active')]))
    await flush()
    expect(root.textContent).toContain('问题 mine')
    expect(root.textContent).not.toContain('old-active')
    auth.applyAuthSession(token('viewer') + '2', true)
    control('加载更多').click()
    await flush()
    auth.applyAuthSession(token('other'))
    await nextTick()
    expect(root.textContent).not.toContain('问题 mine')
    more(ok([item('old-page', 'answered')]))
    await flush()
    expect(root.textContent).not.toContain('old-page')
    expect(list.mock.calls).toEqual([['active', undefined], ['answered', undefined], ['answered', 'mine']])
  })

  it('使用服务端时间计算截止点，保持页面打开不再催促已经到期的问题', async () => {
    vi.useFakeTimers()
    vi.setSystemTime(now + 86400000)
    list.mockResolvedValueOnce(ok([item('deadline', 'open', 10)]))
    const mounted = mount()
    await vi.advanceTimersByTimeAsync(1)
    await mounted
    expect(root.textContent).toContain('不足 1 分钟')
    expect(control('去回复')).toBeDefined()
    await vi.advanceTimersByTimeAsync(10_000)
    expect(root.textContent).not.toContain('去回复')
    expect(root.textContent).toContain('已到期')
    expect(root.textContent).not.toContain('问题 deadline')
    expect(list).toHaveBeenCalledTimes(1)
  })
})
