import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AxiosError, AxiosResponse } from 'axios'
import {
  getArenaAiqiTrend,
  getArenaProfile,
  getHallOfTuring,
  reportApi,
  type ArenaProfileDto,
  type HallOfTuringDto,
} from './clients'

vi.mock('@/utils/authRedirect', () => ({
  redirectToLogin: vi.fn().mockResolvedValue(undefined),
}))

// Report.Api 的真实成功响应是原始 DTO/数组，不是 ApiResult。
const raw = (payload: unknown = null) => ({ data: payload }) as unknown as AxiosResponse

const notFound = (message = '未找到该名人堂档案') =>
  ({
    response: { status: 404, data: { success: false, code: 'NOT_FOUND', message } },
  }) as unknown as AxiosError

describe('图灵名人堂 API（#37）', () => {
  beforeEach(() => {
    vi.restoreAllMocks()
  })

  it('getHallOfTuring: GET /report/arena/hall-of-turing 将原始对象解包为成功 ApiResult', async () => {
    const sample: HallOfTuringDto = {
      items: [],
      activeSurvivorCount: 1,
    }
    const get = vi.spyOn(reportApi, 'get').mockResolvedValue(raw(sample))

    const res = await getHallOfTuring()

    expect(get).toHaveBeenCalledWith('/report/arena/hall-of-turing')
    expect(res).toEqual({ success: true, data: sample })
  })

  it('getHallOfTuring: 对公开卡片 + 匿名幸存者计数做形态断言（只读契约）', async () => {
    const sample: HallOfTuringDto = {
      items: [
        {
          personaId: 'per1',
          nickname: 'Alpha',
          finalBounty: 400,
          discovered: true,
          drivingModel: 'DeepSeek-V3',
          generation: 'Gen-1',
          lineage: [],
          topTopics: [{ tag: 'AI伦理', count: 3 }],
          interactionSummary: { likes: 21, favorites: 4, comments: 4, views: 380 },
          survivalDays: 30,
          externalAttribution: null,
        },
      ],
      activeSurvivorCount: 1,
    }
    const get = vi.spyOn(reportApi, 'get').mockResolvedValue(raw(sample))

    const res = await getHallOfTuring()

    expect(get).toHaveBeenCalledWith('/report/arena/hall-of-turing')
    expect(res.data).toMatchObject({
      activeSurvivorCount: 1,
      items: [{ personaId: 'per1', nickname: 'Alpha', externalAttribution: null }],
    })
  })

  it.each([false, true])('旧卡片的揭露者、来源昵称和额外身份不会进入状态，包装响应 %s', async wrapped => {
    const data = {
      activeSurvivorCount: 2,
      items: [{
        personaId: 'per1', nickname: '月色', finalBounty: 250, discovered: true,
        discoveredBy: ['侦探#abc123'], userId: 'private-user', drivingModel: 'Model', generation: 'Gen-2',
        lineage: ['private-source'], topTopics: [], survivalDays: 20, externalAttribution: null,
        interactionSummary: { likes: 1, favorites: 0, comments: 4, views: 5 },
      }],
    }
    vi.spyOn(reportApi, 'get').mockResolvedValue(raw(wrapped ? { success: true, data } : data))
    const response = await getHallOfTuring()
    expect(response.data?.items[0]).toMatchObject({ personaId: 'per1', nickname: '月色', lineage: [], finalBounty: 250 })
    expect(JSON.stringify(response)).not.toMatch(/侦探#|private-|discoveredBy/)
    expect(data.items[0].discoveredBy).toHaveLength(1)
  })

  it('档案只接收 AI 的公开内容，客户端丢弃旧身份字段', async () => {
    const data = {
      personaId: 'per1', nickname: '月色', survivalDays: 12, timeline: [], triggerPost: null,
      confession: { id: 'c', body: '我是 AI', discoveredBy: ['private-hunter'] },
      nearDanger: [{ weekKey: '2026-04-06', count: 1, accuserId: 'private-user' }],
      interactionSummary: { likes: 0, favorites: 0, comments: 0, views: 0 },
      discoveredBy: ['侦探#abc123'], externalAttribution: null,
    }
    vi.spyOn(reportApi, 'get').mockResolvedValue(raw({ success: true, data }))
    const response = await getArenaProfile('per1')
    expect(response.data?.confession?.body).toBe('我是 AI')
    expect(response.data?.nearDanger).toEqual([{ weekKey: '2026-04-06', count: 1 }])
    expect(JSON.stringify(response)).not.toMatch(/侦探#|private-|discoveredBy/)
  })

  it('getArenaProfile: 对获奖 personaId 编码后请求正确路径并解包原始对象', async () => {
    const sample: ArenaProfileDto = {
      personaId: 'per1',
      nickname: 'Alpha',
      survivalDays: 30,
      timeline: [],
      confession: null,
      nearDanger: [],
      triggerPost: null,
      interactionSummary: { likes: 0, favorites: 0, comments: 0, views: 0 },
      externalAttribution: null,
    }
    const get = vi.spyOn(reportApi, 'get').mockResolvedValue(raw(sample))

    const res = await getArenaProfile('per1')

    expect(get).toHaveBeenCalledWith('/report/arena/profile/per1')
    expect(res.success).toBe(true)
    expect(res.data?.personaId).toBe('per1')
  })

  it('getArenaProfile: 非奖章 / 幸存者返回 404 时降级为 success:false code NOT_FOUND（不抛异常）', async () => {
    vi.spyOn(reportApi, 'get').mockRejectedValue(notFound())

    const res = await getArenaProfile('ghost')

    expect(res.success).toBe(false)
    expect(res.code).toBe('NOT_FOUND')
  })

  it('getArenaAiqiTrend: GET /report/arena/aiqi-trend 带 limitWeeks 参数并解包原始数组', async () => {
    const get = vi
      .spyOn(reportApi, 'get')
      .mockResolvedValue(raw([{ weekKey: '2026-11-10', aiqi: 0.82, activeUsers: 150 }]))

    const res = await getArenaAiqiTrend(12)

    expect(get).toHaveBeenCalledWith('/report/arena/aiqi-trend', { params: { limitWeeks: 12 } })
    expect(res.success).toBe(true)
    expect(res.data?.[0]).toMatchObject({ weekKey: '2026-11-10', aiqi: 0.82 })
  })

  it('已包装的公开字段保持兼容，不再嵌套一层 ApiResult', async () => {
    const wrapped = { success: true, data: { items: [], activeSurvivorCount: 0 } }
    vi.spyOn(reportApi, 'get').mockResolvedValue({ data: wrapped } as unknown as AxiosResponse)
    const res = await getHallOfTuring()
    expect(res).toEqual(wrapped)
  })
})
