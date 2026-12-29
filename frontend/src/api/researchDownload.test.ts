import { beforeEach, describe, expect, it, vi } from 'vitest'
import { applyForResearch, downloadWeekly, getResearchStatus } from './externalAccess'

const model = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }))
const report = vi.hoisted(() => ({ get: vi.fn() }))
vi.mock('./clients', () => ({ modelApi: model, reportApi: report }))

const header = 'week_start,participants,targets,settled_decisions,hits,misses\r\n'
function serve(text: string, mime = 'text/csv') {
  const data = new Blob([text], { type: mime })
  report.get.mockResolvedValueOnce({ data, status: 200 })
  return data
}

describe('研究授权与下载客户端', () => {
  beforeEach(() => { vi.resetAllMocks() })

  it('申请与状态只依赖当前登录，不附带用户编号', async () => {
    model.get.mockResolvedValueOnce({ data: { success: true, data: { status: 'none' } } })
    model.post.mockResolvedValueOnce({ data: { success: true, data: { status: 'pending' } } })
    expect((await getResearchStatus()).data?.status).toBe('none')
    expect((await applyForResearch()).data?.status).toBe('pending')
    expect(model.get).toHaveBeenCalledWith('/forum/research-access/me')
    expect(model.post).toHaveBeenCalledWith('/forum/research-access/request')
  })

  it('下载使用报表客户端且保留其 401 刷新行为', async () => {
    const params = { from: '2026-02-02', to: '2026-03-02' }
    const file = serve(header + '2026-02-02,5,8,13,,\r\n2026-02-09,10,12,12,6,6\r\n', 'text/csv; charset=utf-8')
    expect(await downloadWeekly(params)).toEqual({ success: true, data: { file, weeks: 2 } })
    expect(report.get).toHaveBeenCalledWith('/report/research/weekly.csv', { responseType: 'blob', params })
  })

  it('只有表头时告知无可用周，不把它当作异常', async () => {
    serve(header)
    const result = await downloadWeekly()
    expect(result.data?.weeks).toBe(0)
    expect(report.get).toHaveBeenCalledWith('/report/research/weekly.csv', { responseType: 'blob', params: undefined })
  })

  it.each([[403, 'FORBIDDEN'], [400, 'INVALID_RANGE'], [500, 'REQUEST_FAILED']] as const)(
    '拒绝保存错误响应 %i', async (status, code) => {
      report.get.mockRejectedValue({ response: { status, data: new Blob(['internal']) } })
      expect(await downloadWeekly()).toEqual({ success: false, code })
    },
  )

  it.each([
    ['<html>error</html>', 'text/html'], ['internal', 'text/csv'],
    [header + '2026-02-09,1,2,3,=value,mail\r\n', 'text/csv'],
  ])('拒绝非预期文件 %s', async (text, mime) => {
    serve(text, mime)
    expect((await downloadWeekly()).success).toBe(false)
  })
})
