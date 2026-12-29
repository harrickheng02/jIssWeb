import { createPinia, disposePinia, setActivePinia } from 'pinia'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, expect, it } from 'vitest'
import {
  getMyForumReport, listMyForumReports, submitForumReport, postModReportAcknowledge, patchModerationForumReportStatus,
} from './clients'

const server = setupServer()
const endpoint = 'http://localhost:3000/api/forum'
const submission = { targetId: 'p', targetType: 'post' as const, reason: ' 说明 ' }
let pinia: ReturnType<typeof createPinia>

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
beforeEach(() => { pinia = createPinia(); setActivePinia(pinia) })
afterEach(() => { server.resetHandlers(); disposePinia(pinia) })
afterAll(() => server.close())

it('本人列表只发送页码、每页条数、有效筛选，详情只发送转义后的编号', async () => {
  const requests: string[] = []
  server.use(http.get(endpoint + '/me/reports*', ({ request }) => {
    const { pathname, search } = new URL(request.url)
    requests.push(pathname + search)
    return HttpResponse.json({ success: true, data: {} })
  }))
  await listMyForumReports()
  await listMyForumReports(2, 12, 'processing')
  await getMyForumReport('R#42?')
  expect(requests).toEqual([
    '/api/forum/me/reports?page=1&pageSize=20',
    '/api/forum/me/reports?page=2&pageSize=12&status=processing',
    '/api/forum/me/reports/R%2342%3F',
  ])
})

it.each(['', '.', '..', ' / ', 'r/2', 'r\\2', ' r'])('拒绝含糊的记录编号 %j', async id => {
  let requests = 0
  server.use(http.get('*', () => { requests++; return HttpResponse.json({}) }))
  expect(await getMyForumReport(id)).toMatchObject({ success: false, code: 'REPORT_NOT_FOUND' })
  expect(requests).toBe(0)
})

it('只有详情 404 视为不可用，服务异常仍可重试', async () => {
  server.use(http.get(endpoint + '/me/reports/:id', ({ params }) =>
    HttpResponse.json({ success: false, message: '内部原因' }, { status: Number(params.id) })))
  const missing = await getMyForumReport('404')
  expect(missing).toMatchObject({ success: false, code: 'REPORT_NOT_FOUND' })
  expect(JSON.stringify(missing)).not.toContain('内部原因')
  await expect(getMyForumReport('500')).rejects.toThrow()
})

it('重复提交保留错误码及原编号，丢弃无关字段，不修改原说明', async () => {
  let sent: unknown
  server.use(http.post(endpoint + '/reports', async ({ request }) => {
    sent = await request.json()
    return HttpResponse.json({ success: false, code: 'DUPLICATE_PENDING_REPORT',
      data: { id: 'old', reason: '原始说明', handledBySub: 'admin' } }, { status: 409 })
  }))
  const result = await submitForumReport(submission)
  expect(sent).toEqual({ ...submission, reason: '说明' })
  expect(result).toMatchObject({ success: false, code: 'DUPLICATE_PENDING_REPORT' })
  expect(result.data).toEqual({ id: 'old' })
})

it.each([
  [400, 'DUPLICATE_PENDING_REPORT', 'not-409'],
  [409, 'OTHER_CONFLICT', 'not-duplicate'],
  [409, 'DUPLICATE_PENDING_REPORT', '..'],
  [409, 'DUPLICATE_PENDING_REPORT', null],
  [409, 'DUPLICATE_PENDING_REPORT', 12],
])('忽略无效的回执 %j %s %j', async (status, code, id) => {
  server.use(http.post(endpoint + '/reports', () => HttpResponse.json(
    { success: false, code, data: { id } }, { status: Number(status) },
  )))
  expect((await submitForumReport(submission)).data).toBeUndefined()
})

it.each([408, 500, 502, 503, 504])('提交结果可能不确定的 %d 允许核对，避免显示内部错误', async status => {
  server.use(http.post(endpoint + '/reports', () => HttpResponse.json(
    { success: false, code: 'INTERNAL_ERROR', message: 'internal-error', data: { id: 'unconfirmed' } }, { status },
  )))
  const result = await submitForumReport(submission)
  expect(result).toMatchObject({ success: false, code: 'REQUEST_FAILED' })
  expect(result.data).toBeUndefined()
  expect(result.message).not.toContain('internal-error')
})

it('治理决定发送原始 UTC 值，避免本地时区转换和毫秒损失', async () => {
  const seen: Array<[string, string | null]> = []
  const stamp = '2026-12-01T01:21:11.094Z'
  server.use(http.all('http://localhost:3000/api/mod/reports/*', ({ request }) => {
    const url = new URL(request.url)
    seen.push([request.method + ' ' + url.pathname, url.searchParams.get('expectedUpdatedAtUtc')])
    return HttpResponse.json({ success: false, code: 'REPORT_CHANGED' }, { status: 409 })
  }))
  expect(await postModReportAcknowledge('r1', stamp)).toMatchObject({ success: false, code: 'REPORT_CHANGED' })
  expect(await patchModerationForumReportStatus('r1', 'resolved', stamp)).toMatchObject({
    success: false, code: 'REPORT_CHANGED',
  })
  expect(seen).toEqual([
    ['POST /api/mod/reports/r1/acknowledge', stamp], ['PATCH /api/mod/reports/r1', stamp],
  ])
})
