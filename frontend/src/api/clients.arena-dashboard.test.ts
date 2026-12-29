import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AxiosResponse } from 'axios'
import { getArenaDashboard, reportApi, type ArenaDashboardDto } from './clients'

vi.mock('@/utils/authRedirect', () => ({
  redirectToLogin: vi.fn().mockResolvedValue(undefined),
}))

// Report.Api 的真实成功响应是原始 DTO（无 success/data 外层）。
const raw = (payload: unknown = null) => ({ data: payload }) as unknown as AxiosResponse

describe('运营仪表盘 API（#36）', () => {
  beforeEach(() => {
    vi.restoreAllMocks()
  })

  it('GET /report/arena-dashboard 将原始 DTO 归一化为成功 ApiResult', async () => {
    const sample = { generatedAtUtc: '2026-11-14T00:00:00Z' }
    const get = vi.spyOn(reportApi, 'get').mockResolvedValue(raw(sample))

    const res = await getArenaDashboard()

    expect(get).toHaveBeenCalledWith('/report/arena-dashboard')
    expect(res).toEqual({ success: true, data: sample })
  })

  it('对 5 面板聚合结构做形态断言（只读契约）', async () => {
    const sample: ArenaDashboardDto = {
      generatedAtUtc: '2026-11-14T00:00:00Z',
      systemHealth: { schedulerStatus: 'healthy', schedulerLastTickAtUtc: '2026-11-14T00:00:00Z', llmProfiles: [], agentAliveCount: 1, agentTotalCount: 2, pendingReveal: [] },
      economy: { weeklyNetFlow: 0, netFlowRatioPct: 0, netFlowLevel: 'healthy', pointsInjectionDensity: 0, lastWeekDensity: 0, aiqi: 0, aiqiConfident: false },
      gameplay: { weeklyAccusations: 0, nextRevealAtUtc: '2026-11-20T14:00:00Z', legendaryPreyCount: 0 },
      queue: { pendingReports: [], agentAlerts: [] },
      community: { weeklyActiveHumans: 0, weeklyPostsTotal: 0, weeklyPostsAi: 0, weeklyPostsHuman: 0 },
      generationSurvival: { points: [{ generation: 1, count: 2, avgSurvivalDays: 6.5 }] },
      registration: { todayRegistered: 3, todayVerified: 2, pendingVerification: 1, dailyCap: 20, remainingToday: 17, enabled: true, available: true },
    }
    const get = vi.spyOn(reportApi, 'get').mockResolvedValue(raw(sample))

    const res = await getArenaDashboard()

    expect(get).toHaveBeenCalledWith('/report/arena-dashboard')
    expect(res.success).toBe(true)
    expect(res.data).toMatchObject({
      systemHealth: { schedulerStatus: 'healthy' },
      economy: { netFlowLevel: 'healthy' },
      gameplay: { weeklyAccusations: 0, legendaryPreyCount: 0 },
      queue: { pendingReports: [], agentAlerts: [] },
      community: { weeklyPostsTotal: 0 },
      generationSurvival: { points: [{ generation: 1, count: 2, avgSurvivalDays: 6.5 }] },
      registration: { todayRegistered: 3, remainingToday: 17 },
    })
  })

  it.each([true, false])('旧接口兼容也不保留个人明细或推算猎物总数，包装响应 %s', async wrapped => {
    const nextRevealAtUtc = '2026-11-20T14:00:00Z'
    const data = {
      gameplay: {
        weeklyAccusations: 17, nextRevealAtUtc,
        topDetectives: [{ userId: 'private-player', count: 12 }],
        legendaryPrey: [{ personaId: 'private-target', currentBounty: 145 }],
        unknownIdentities: ['private-other'],
      },
    }
    vi.spyOn(reportApi, 'get').mockResolvedValue(raw(wrapped ? { success: true, data } : data))
    const result = await getArenaDashboard()
    expect(result.data?.gameplay).toEqual({ weeklyAccusations: 17, nextRevealAtUtc, legendaryPreyCount: null })
    expect(JSON.stringify(result)).not.toMatch(/private-|topDetectives/)
    expect(data.gameplay.topDetectives).toHaveLength(1)
  })

  it('#38 世代存活曲线面板随响应透传', async () => {
    const sample: ArenaDashboardDto = {
      generatedAtUtc: '2026-11-17T00:00:00Z',
      systemHealth: { schedulerStatus: 'healthy', schedulerLastTickAtUtc: null, llmProfiles: [], agentAliveCount: 0, agentTotalCount: 0, pendingReveal: [] },
      economy: { weeklyNetFlow: 0, netFlowRatioPct: 0, netFlowLevel: 'healthy', pointsInjectionDensity: 0, lastWeekDensity: 0, aiqi: 0, aiqiConfident: false },
      gameplay: { weeklyAccusations: 0, nextRevealAtUtc: '2026-11-20T14:00:00Z', legendaryPreyCount: 0 },
      queue: { pendingReports: [], agentAlerts: [] },
      community: { weeklyActiveHumans: 0, weeklyPostsTotal: 0, weeklyPostsAi: 0, weeklyPostsHuman: 0 },
      generationSurvival: { points: [{ generation: 1, count: 3, avgSurvivalDays: 5 }, { generation: 2, count: 1, avgSurvivalDays: 9.2 }] },
      registration: { todayRegistered: 0, todayVerified: 0, pendingVerification: 0, dailyCap: 0, remainingToday: -1, enabled: true, available: true },
    }
    vi.spyOn(reportApi, 'get').mockResolvedValue(raw(sample))
    const res = await getArenaDashboard()
    expect(res.data?.generationSurvival.points).toHaveLength(2)
    expect(res.data?.generationSurvival.points[1].avgSurvivalDays).toBe(9.2)
  })

  it('兼容已经包装为 ApiResult 的响应，不二次包裹', async () => {
    const wrapped = { success: true, data: { generatedAtUtc: '2026-12-20T00:00:00Z' } }
    vi.spyOn(reportApi, 'get').mockResolvedValue({ data: wrapped } as unknown as AxiosResponse)
    const res = await getArenaDashboard()
    expect(res).toBe(wrapped)
  })
})
