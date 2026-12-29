import { createPinia, setActivePinia } from 'pinia'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, beforeAll, expect, it } from 'vitest'
import { listMyForumPosts, listMyForumReplies, listMyForumFavorites } from './clients'

const server = setupServer()
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterAll(() => server.close())

it('按作者状态与页码查询，不发送身份，默认全部与收藏保留原接口', async () => {
  setActivePinia(createPinia())
  const requests: string[] = []
  server.use(http.get('http://localhost:3000/api/forum/me/:kind', ({ request }) => {
    const { pathname, search } = new URL(request.url)
    requests.push(pathname + search)
    return HttpResponse.json({ success: true, data: { items: [] } })
  }))
  await listMyForumPosts(2, 20, 'pending_review')
  await listMyForumReplies(1, 10, 'published')
  await listMyForumPosts()
  await listMyForumReplies(2, 20, 'all')
  await listMyForumFavorites()
  expect(requests).toEqual([
    '/api/forum/me/posts?page=2&pageSize=20&state=pending_review',
    '/api/forum/me/replies?page=1&pageSize=10&state=published',
    '/api/forum/me/posts?page=1&pageSize=20',
    '/api/forum/me/replies?page=2&pageSize=20',
    '/api/forum/me/favorites?page=1&pageSize=20',
  ])
})
