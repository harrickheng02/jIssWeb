import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'

import {
  behaviorScan,
  getPointsBalance,
  getPointsHistory,
  getSkillCatalog,
  getSkillOrder,
  getSkillOrders,
  getSkillShop,
  publicInquiry,
  purchaseSkill,
} from './accounting'

const base = 'http://localhost:3000/api/accounting'
const effects = 'http://localhost:3000/api/arena/skills'

const server = setupServer()

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

describe('accounting API client', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    server.use(
      http.get(`${base}/points/balance`, () =>
        HttpResponse.json({ success: true, data: { balance: 120 } }),
      ),
      http.get(`${base}/points/history`, () =>
        HttpResponse.json({
          success: true,
          data: [
            { type: 'accusation_hit', delta: 50, balanceAfter: 120, occurredAtUtc: '2026-02-02T00:00:00Z' },
          ],
        }),
      ),
      http.get(`${base}/skills/catalog`, () =>
        HttpResponse.json({
          success: true,
          data: [
            { skillId: 'behavior_scan', name: '行为扫描', price: 30 },
            { skillId: 'death_shield', name: '免死护盾', price: 50 },
            { skillId: 'public_inquiry', name: '公开质询', price: 80 },
          ],
        }),
      ),
    )
  })

  it('getPointsBalance 解析余额', async () => {
    const r = await getPointsBalance()
    expect(r.success).toBe(true)
    expect(r.data?.balance).toBe(120)
  })

  it('getPointsHistory 解析流水数组', async () => {
    const r = await getPointsHistory(1, 20)
    expect(r.success).toBe(true)
    expect(r.data?.[0]?.delta).toBe(50)
  })

  it('getSkillCatalog 返回三个技能', async () => {
    const r = await getSkillCatalog()
    expect(r.success).toBe(true)
    expect(r.data).toHaveLength(3)
    expect(r.data?.[0]?.skillId).toBe('behavior_scan')
  })

  it('从本人接口读余额、价格与未使用的次数，不向服务端指定购买者', async () => {
    const data = { balance: 90, skills: [{ skillId: 'behavior_scan', name: '行为扫描', price: 30, owned: 2 }] }
    server.use(http.get(base + '/skills/me', ({ request }) => {
      expect(new URL(request.url).search).toBe('')
      return HttpResponse.json({ success: true, data })
    }))
    expect((await getSkillShop()).data).toEqual(data)
  })

  it('purchaseSkill 发送 skillId 并解析结果', async () => {
    server.use(
      http.post(`${base}/skills/purchase`, async ({ request }) => {
        const body = (await request.json()) as { skillId: string }
        expect(body.skillId).toBe('behavior_scan')
        return HttpResponse.json({ success: true })
      }),
    )
    const r = await purchaseSkill('behavior_scan')
    expect(r.success).toBe(true)
  })

  it('purchaseSkill 余额不足时返回 success=false', async () => {
    server.use(
      http.post(`${base}/skills/purchase`, () =>
        HttpResponse.json({ success: false, message: '积分不足', code: 'INSUFFICIENT_BALANCE' }),
      ),
    )
    const r = await purchaseSkill('public_inquiry')
    expect(r.success).toBe(false)
    expect(r.code).toBe('INSUFFICIENT_BALANCE')
  })

  it('购买只携带技能和原订单号，按本人订单号核对，按游标读取下一页', async () => {
    const orderId = '29db131b-1000-4567-8f00-123456789000'
    const data = { orderId, skillId: 'behavior_scan', status: 'available', price: 30, balanceAfter: 70,
      purchasedAtUtc: '2026-12-01T08:00:00Z', name: '行为扫描' }
    server.use(
      http.post(base + '/skills/purchase', async ({ request }) => {
        expect(await request.json()).toEqual({ skillId: 'behavior_scan', orderId })
        return HttpResponse.json({ success: true, data })
      }),
      http.get(base + '/skills/orders/' + orderId, ({ request }) => {
        expect(new URL(request.url).search).toBe('')
        return HttpResponse.json({ success: true, data })
      }),
      http.get(base + '/skills/orders', ({ request }) => {
        expect(Object.fromEntries(new URL(request.url).searchParams)).toEqual({ before: orderId, size: '5' })
        return HttpResponse.json({ success: true, data: { items: [], nextCursor: null } })
      }),
    )
    expect((await purchaseSkill('behavior_scan', orderId)).data).toEqual(data)
    expect((await getSkillOrder(orderId)).data).toEqual(data)
    expect((await getSkillOrders(orderId)).data).toEqual({ items: [], nextCursor: null })
  })

  it('仅将明确的订单未找到视为可以重试原单，不能把网关错误视为未扣款', async () => {
    const path = base + '/skills/orders/:key'
    const missing = { success: false, code: 'ORDER_NOT_FOUND' }
    server.use(http.get(path, () => HttpResponse.json(missing, { status: 404 })))
    expect(await getSkillOrder('key')).toEqual(missing)
    server.use(http.get(path, () => new HttpResponse('no route', { status: 404 })))
    await expect(getSkillOrder('key')).rejects.toThrow()
    server.use(http.get(path, () => HttpResponse.json(missing, { status: 500 })))
    await expect(getSkillOrder('key')).rejects.toThrow()
  })

  it('扫描使用论坛域 POST，地址栏不带目标', async () => {
    server.use(http.post(effects + '/behavior-scan', async ({ request }) => {
      expect(new URL(request.url).search).toBe('')
      expect(await request.json()).toEqual({ targetUserId: 'target1' })
      return HttpResponse.json({ success: true, data: [{ word: 'alpha', count: 4 }] })
    }))
    const r = await behaviorScan('target1')
    expect(r.data?.[0]?.word).toBe('alpha')
  })

  it('公开质询保留回执中的帖子编号与待审状态', async () => {
    const data = { postId: 'p999', state: 'pending_review' }
    server.use(http.post(effects + '/public-inquiry', async ({ request }) => {
      expect(await request.json()).toEqual({ targetUserId: 'target1', question: '你怎么看？' })
      return HttpResponse.json({ success: true, data })
    }))
    expect((await publicInquiry('target1', '你怎么看？')).data).toEqual(data)
  })

  it.each([
    [403, 'SKILL_NOT_OWNED'], [403, 'FORUM_MUTED'], [400, 'BLOCKED_CONTENT'], [429, 'RATE_LIMITED'],
  ])('返回 HTTP %s 的业务原因 %s', async (status, code) => {
    server.use(http.post(effects + '/public-inquiry', () =>
      HttpResponse.json({ success: false, code, message: '暂时不可用' }, { status })))
    expect(await publicInquiry('target1', '你怎么看？')).toMatchObject({ success: false, code })
  })

  it('服务端异常不伪装成业务拒绝，也不重试扣次', async () => {
    let calls = 0
    server.use(http.post(effects + '/behavior-scan', () => {
      calls++
      return HttpResponse.json({ success: false, code: 'SERVER_ERROR' }, { status: 500 })
    }))
    await expect(behaviorScan('target1')).rejects.toThrow()
    expect(calls).toBe(1)
  })
})
