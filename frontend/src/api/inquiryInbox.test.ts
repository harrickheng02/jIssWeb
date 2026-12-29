import { createPinia, setActivePinia } from 'pinia'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, expect, it } from 'vitest'
import { getForumPost } from './clients'
import { listReceivedInquiries } from './arena'

const server = setupServer()
const endpoint = 'http://localhost:3000/api/arena/skills/inquiries'

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

it('质询列表只提交分类、公开帖子游标和页大小，不能指定收件人', async () => {
  setActivePinia(createPinia())
  const queries: URLSearchParams[] = []
  const data = { items: [], nextCursor: null, asOfUtc: '2026-12-29T00:00:00Z' }
  server.use(http.get(endpoint, ({ request }) => {
    queries.push(new URL(request.url).searchParams)
    return HttpResponse.json({ success: true, data })
  }))
  expect((await listReceivedInquiries('active')).data).toEqual(data)
  await listReceivedInquiries('answered', 'post-two')
  expect(queries.map(q => Object.fromEntries(q))).toEqual([
    { scope: 'active', size: '10' }, { scope: 'answered', after: 'post-two', size: '10' },
  ])
})

it('只有明确的无效分页响应可触发重新定位，其他请求错误不能视为游标过期', async () => {
  setActivePinia(createPinia())
  const expired = { success: false, code: 'INVALID_INQUIRY_PAGE' }
  server.use(http.get(endpoint, () => HttpResponse.json(expired, { status: 400 })))
  expect(await listReceivedInquiries('active', 'removed')).toEqual(expired)
  server.use(http.get(endpoint, () => HttpResponse.json({ success: false, code: 'OTHER' }, { status: 400 })))
  await expect(listReceivedInquiries('active', 'removed')).rejects.toThrow()
})

it('列表读取失败不能伪装成空列表', async () => {
  setActivePinia(createPinia())
  server.use(http.get(endpoint, () => new HttpResponse(null, { status: 503 })))
  await expect(listReceivedInquiries('expired')).rejects.toThrow()
})

it('原帖按响应时间校准个人期限，不依赖设备日期', async () => {
  setActivePinia(createPinia())
  const clock = new Date('2026-12-01T10:00:00Z')
  const data = { id: 'post-one', myInquiry: { respondByUtc: '2026-12-01T10:05:00Z', responded: false } }
  server.use(http.get('http://localhost:3000/api/forum/posts/post-one', () =>
    HttpResponse.json({ success: true, data }, { headers: { Date: clock.toUTCString() } })))
  const started = Date.now()
  const result = await getForumPost('post-one')
  expect(result.data?.myInquiry?.clockOffsetMs).toBeGreaterThanOrEqual(clock.getTime() - Date.now())
  expect(result.data?.myInquiry?.clockOffsetMs).toBeLessThanOrEqual(clock.getTime() - started)
})
