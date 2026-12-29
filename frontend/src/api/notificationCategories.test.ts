import { createPinia, setActivePinia } from 'pinia'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, expect, it } from 'vitest'
import { listForumNotifications, markAllForumNotificationsRead, markForumNotificationCategoryRead, markForumNotificationRead } from './clients'

const endpoint = 'http://localhost:3000/api/forum/notifications'
const server = setupServer()
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
beforeEach(() => setActivePinia(createPinia()))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

it('通知分类与未读分页一起提交，不提供收件人参数', async () => {
  const queries: Record<string, string>[] = []
  const unreadCounts = { all: 5, replies: 2, inquiries: 1, rewards: 2, system: 0 }
  server.use(http.get(endpoint, ({ request }) => {
    queries.push(Object.fromEntries(new URL(request.url).searchParams))
    return HttpResponse.json({ success: true, data: { items: [], unreadCounts } })
  }))
  const result = await listForumNotifications(2, 20, true, 'replies')
  expect(result.data?.unreadCounts).toEqual(unreadCounts)
  await listForumNotifications()
  expect(queries).toEqual([
    { page: '2', pageSize: '20', unreadOnly: 'true', category: 'replies' },
    { page: '1', pageSize: '20', unreadOnly: 'false' },
  ])
})

it('单条、单类、全部分别调用独立接口，分类操作失败不会扩大范围', async () => {
  const paths: string[] = []
  server.use(http.post(endpoint + '/*', ({ request }) => {
    const path = request.url.slice(endpoint.length)
    paths.push(path)
    if (path.includes('system')) return new HttpResponse(null, { status: 404 })
    return HttpResponse.json({ success: true })
  }))
  await markForumNotificationRead('one/two')
  await markForumNotificationCategoryRead('inquiries')
  await expect(markForumNotificationCategoryRead('system')).rejects.toThrow()
  await markAllForumNotificationsRead()
  expect(paths).toEqual(['/one%2Ftwo/read', '/categories/inquiries/read', '/categories/system/read', '/read-all'])
})
