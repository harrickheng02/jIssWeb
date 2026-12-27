import { beforeEach, describe, expect, it, vi } from 'vitest'
import { reportApi } from '@/api/clients'
import { useCommunityPeriod } from './useCommunityPeriod'

vi.mock('@/utils/authRedirect', () => ({ redirectToLogin: vi.fn() }))
beforeEach(() => { vi.restoreAllMocks() })

describe('社区区间报表', () => {
  it('按上海自然日选取最近七日，包含首尾并支持跨年', async () => {
    const get = vi.spyOn(reportApi, 'get').mockResolvedValue({ data: [] })
    const report = useCommunityPeriod(new Date('2026-12-31T17:00:00Z'))
    await report.query()
    expect(get).toHaveBeenCalledWith('/report/community/posts', {
      params: { fromUtc: '2026-12-25T16:00:00.000Z', toUtc: '2027-01-01T16:00:00.000Z' },
    })
    expect(report.result.value).toBeNull()
    expect(report.error.value).toBe('')
  })

  it('允许 31 天，修改日期后移除旧结果', async () => {
    const data = { postsTotal: 4, postsAi: 1, postsHuman: 3 }
    vi.spyOn(reportApi, 'get').mockResolvedValue({ data: [data] })
    const report = useCommunityPeriod()
    report.start.value = '2026-05-01'
    report.end.value = '2026-05-31'
    await report.query()
    expect(report.result.value).toEqual(data)
    report.start.value = '2026-05-02'
    expect(report.result.value).toBeUndefined()
  })

  it.each(['', '2026-04-30', '2026-06-01', '2026-05-32'])('拒绝无效结束日期 %s', async end => {
    const get = vi.spyOn(reportApi, 'get')
    const report = useCommunityPeriod()
    report.start.value = '2026-05-01'
    report.end.value = end
    await report.query()
    expect(report.error.value).toBeTruthy()
    expect(get).not.toHaveBeenCalled()
  })

  it('权限错误有独立提示，允许重试，服务故障不显示空集', async () => {
    vi.spyOn(reportApi, 'get')
      .mockRejectedValueOnce({ isAxiosError: true, response: { status: 403 } })
      .mockRejectedValueOnce(new Error())
    const report = useCommunityPeriod()
    await report.query()
    expect(report.error.value).toContain('权限')
    await report.query()
    expect(report.error.value).toContain('失败')
    expect(report.result.value).toBeUndefined()
    expect(report.loading.value).toBe(false)
  })
})
