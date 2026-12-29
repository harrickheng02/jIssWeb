import type { LocationQuery } from 'vue-router'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { myWeeklyResults, weeklyRecap } from './weeklyRecap'
import { mondayOf, readWeeklyQuery, weeklyLocation, weeklyReturnLocation } from '@/utils/weeklyLinks'

const { get } = vi.hoisted(() => ({ get: vi.fn() }))
vi.mock('./clients', () => ({ reportApi: { get } }))
const week = '2026-04-06'
const card = { postId: 'post-1', nickname: '山川', title: '自白', excerpt: '很多年前。' }
const report = {
  week, publishedAtUtc: '2026-04-17T14:00:00Z', previousWeek: '2026-03-30', nextWeek: null,
  page: 1, pageSize: 12, total: 1, items: [card],
}
const ok = (data: unknown) => ({ data: { success: true, data } })
beforeEach(() => { vi.resetAllMocks() })

describe('战报地址与登录返回', () => {
  it('不指定周时读最新，指定日期时归到上海自然周周一', () => {
    expect(readWeeklyQuery({})).toEqual({ week: null, page: 1 })
    expect(readWeeklyQuery({ week })).toEqual({ week, page: 1 })
    expect(readWeeklyQuery({ week, page: '2' })).toEqual({ week, page: 2 })
    expect(mondayOf('2026-04-12')).toBe(week)
    expect(mondayOf('2026-01-01')).toBe('2025-12-29')
    expect(mondayOf('2024-02-29')).toBe('2024-02-26')
    expect(mondayOf('2025-02-29')).toBeNull()
    expect(mondayOf('not-a-date')).toBeNull()
  })

  it.each<LocationQuery>([
    { week: [week, week] }, { page: '2' }, { week: '2026-04-07' }, { week: '2026-02-30' },
    { week, page: '0' }, { week, page: '01' }, { week, page: '2147483647' }, { week, page: '1.5' },
    { week, page: ['2'] }, { week, userId: 'another' }, { week: null }, { week: '' },
  ])('拒绝不明确的周和页码 %o', query => {
    expect(readWeeklyQuery(query)).toBeNull()
  })

  it('只返回明确的站内战报，不接受外部或任意页面跳转', () => {
    const query = { from: 'arena-weekly', week, page: '3' }
    expect(weeklyReturnLocation(query)).toEqual({ path: '/arena/weekly', query: { week, page: '3' } })
    expect(weeklyLocation(week)).toEqual({ path: '/arena/weekly', query: { week } })
    expect(weeklyReturnLocation({ ...query, from: 'elsewhere' })).toBeNull()
    expect(weeklyReturnLocation({ ...query, redirect: 'https://not-the-forum.example' })).toBeNull()
    expect(weeklyReturnLocation({ ...query, page: '-2' })).toBeNull()
    expect(weeklyReturnLocation({ from: 'arena-weekly' })).toBeNull()
    expect(weeklyReturnLocation({})).toBeNull()
  })
})

describe('独立战报客户端', () => {
  it('公开页没有用户参数，个人战绩只提交选中周', async () => {
    get.mockResolvedValueOnce(ok(report)).mockResolvedValueOnce(ok(report)).mockResolvedValueOnce(ok({ week, hits: 2, misses: 3 }))
    expect(await weeklyRecap({ week: null, page: 1 })).toEqual({ success: true, data: report })
    expect(get).toHaveBeenLastCalledWith('/report/arena/weekly', { params: {} })
    await weeklyRecap({ week, page: 1 })
    expect(get).toHaveBeenLastCalledWith('/report/arena/weekly', { params: { week, page: 1 } })
    expect(await myWeeklyResults(week)).toEqual({ success: true, data: { week, hits: 2, misses: 3 } })
    expect(get).toHaveBeenLastCalledWith('/report/arena/weekly/me', { params: { week } })
  })

  it.each([
    { ...report, week: '2026-04-13' }, { ...report, page: 2 }, { ...report, total: 0 },
    { ...report, nextWeek: week }, { ...report, previousWeek: '2026-04-20' },
    { ...report, publishedAtUtc: 'bad' }, { ...report, items: [{ ...card, postId: '../private' }] },
    { ...report, items: [{ ...card, nickname: null }] }, { ...report, pageSize: 100 },
  ])('拒绝与请求不符的战报或详情链接 %#', async value => {
    get.mockResolvedValueOnce(ok(value))
    expect((await weeklyRecap({ week, page: 1 })).success).toBe(false)
  })

  it.each([
    { week, hits: -1, misses: 2 }, { week, hits: 2.5, misses: 0 }, { week, hits: 1 },
    { week: '2026-04-13', hits: 1, misses: 0 },
  ])('个人结果异常时不显示错误的战绩 %#', async value => {
    get.mockResolvedValueOnce(ok(value))
    expect((await myWeeklyResults(week)).success).toBe(false)
  })

  it.each([[404, 'UNAVAILABLE'], [400, 'INVALID'], [403, 'FORBIDDEN'], [500, 'FAILED']] as const)(
    '不展示原始后端错误 %i', async (status, code) => {
      get.mockRejectedValueOnce({ response: { status, data: { message: 'private text' } } })
      expect(await weeklyRecap({ week, page: 1 })).toEqual({ success: false, code })
    },
  )
})
