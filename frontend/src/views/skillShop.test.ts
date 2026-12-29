import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, defineComponent, h, nextTick, ref, type Component } from 'vue'
import { createPinia, disposePinia, setActivePinia } from 'pinia'
import { ElButton, ElInput } from 'element-plus'
import { useAuthStore } from '@/stores/auth'
import SkillShopView from './SkillShopView.vue'
import PointsPanel from '@/components/forum/PointsPanel.vue'

const api = vi.hoisted(() => ({
  accuseUser: vi.fn(), getSkillShop: vi.fn(), purchaseSkill: vi.fn(), publicInquiry: vi.fn(),
  getSkillOrder: vi.fn(), getSkillOrders: vi.fn(),
  behaviorScan: vi.fn(), getPointsBalance: vi.fn(), getPointsHistory: vi.fn(),
}))
vi.mock('@/api/accounting', () => api)
vi.mock('@/api/arena', () => ({ accuseUser: api.accuseUser }))
const token = (sub: string) => 'x.' + btoa(JSON.stringify({ sub })) + '.sig'
const ok = (data: unknown) => ({ success: true, data })
const snapshot = (balance = 100, scans = 0, questions = 0, shields = 1) => ok({
  balance,
  skills: [
    { skillId: 'behavior_scan', name: '行为扫描', price: 30, owned: scans },
    { skillId: 'death_shield', name: '免死护盾', price: 50, owned: shields },
    { skillId: 'public_inquiry', name: '公开质询', price: 80, owned: questions },
  ],
})
const savedOrders = () => sessionStorage.getItem('jissweb.skills.unconfirmed') ?? ''
const orderKey = 'b7e8a399-72c8-4aa2-a236-af0898d9c63a'
const otherKey = '3cd517e0-48f4-49d2-a10c-ca7d3697378e'
const order = (orderId: string, status: 'available' | 'processing' | 'used' = 'available') => ({
  orderId, status, skillId: 'behavior_scan', name: '行为扫描', price: 30, balanceAfter: 70,
  purchasedAtUtc: '2026-01-01T00:00:00Z',
})
const buyScan = async () => {
  button('购买一次', card('行为扫描')).click()
  await nextTick()
  button('确认购买').click()
  await settle()
}
const target = ref<{ id: string; label: string }>()
const root = document.createElement('div')
let app: ReturnType<typeof createApp>
let pinia: ReturnType<typeof createPinia>
let auth: ReturnType<typeof useAuthStore>

function delay(mock: ReturnType<typeof vi.fn>) {
  let finish!: (data: unknown) => void
  mock.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  return finish
}

async function settle() {
  await new Promise(resolve => setTimeout(resolve, 0))
  await nextTick()
}

async function mount(component: Component = SkillShopView) {
  app = createApp({ render: () => h(component, { target: target.value }) })
  app.use(pinia).use(ElButton).use(ElInput)
  app.component('RouterLink', defineComponent({
    props: ['to'],
    setup(props, { slots }) {
      return () => h('a', { href: JSON.stringify(props.to) }, slots.default?.())
    },
  }))
  app.mount(root)
  await settle()
}

function card(name: string) {
  const el = Array.from(root.querySelectorAll('article')).find(x => x.textContent?.includes(name))
  expect(el, name).toBeDefined()
  return el!
}

function button(text: string, within: HTMLElement = root) {
  const el = Array.from(within.querySelectorAll('button')).find(x => x.textContent?.trim() === text)
  expect(el, text).toBeDefined()
  return el!
}

async function fill(selector: 'input' | 'textarea', value: string) {
  const control = root.querySelector(selector)!
  control.value = value
  control.dispatchEvent(new Event('input', { bubbles: true }))
  await settle()
}

beforeEach(() => {
  vi.resetAllMocks()
  pinia = createPinia()
  setActivePinia(pinia)
  auth = useAuthStore()
  auth.applyAuthSession(token('buyer'))
  target.value = { id: 'private-user', label: '小北' }
  api.getSkillOrder.mockResolvedValue({ success: false, code: 'ORDER_NOT_FOUND' })
  api.getSkillOrders.mockResolvedValue(ok({ items: [] }))
  api.getSkillShop.mockResolvedValue(snapshot())
})

afterEach(() => {
  app.unmount()
  vi.useRealTimers()
  vi.restoreAllMocks()
  disposePinia(pinia)
  localStorage.clear()
  sessionStorage.clear()
})

describe('侦探技能', () => {
  it('首次没有积分和库存时说明如何赚取积分，并允许直接前往论坛', async () => {
    target.value = undefined
    api.getSkillShop.mockResolvedValue(snapshot(0, 0, 0, 0))
    await mount()
    expect(root.textContent).toContain('指认命中')
    expect(root.textContent).toContain('误判')
    expect(root.querySelector('a[href*="home"]')?.textContent).toContain('去论坛')
    expect(root.querySelector('input')).toBeNull()
    expect(button('还差 30 分').disabled).toBe(true)
    expect(api.purchaseSkill).not.toHaveBeenCalled()
  })

  it('在其他作者的空库存弹窗中可单独匿名标记，打开弹窗本身不提交', async () => {
    api.getSkillShop.mockResolvedValue(snapshot(0, 0, 0, 0))
    await mount()
    expect(root.textContent).toContain('误判')
    expect(button('怀疑是 AI？')).toBeDefined()
    expect(root.innerHTML).not.toContain('private-user')
    expect(api.accuseUser).not.toHaveBeenCalled()
    expect(api.purchaseSkill).not.toHaveBeenCalled()
  })

  it('上一条已发布的回执不能被当成下一条失败质询的回执', async () => {
    api.getSkillShop.mockResolvedValueOnce(snapshot(0, 0, 2)).mockResolvedValue(snapshot(0, 0, 1))
    api.publicInquiry.mockResolvedValueOnce(ok({ postId: 'previous', state: 'published' }))
      .mockResolvedValueOnce({ success: false, code: 'RATE_LIMITED', message: '请求过于频繁' })
    await mount()
    await fill('textarea', '第一次提问')
    button('发布质询').click()
    await settle()
    expect(root.textContent).toContain('已发布')
    await fill('textarea', '再提一个问题')
    button('发布质询').click()
    await settle()
    expect(root.textContent).toContain('请求过于频繁')
    expect(root.textContent).not.toContain('已发布')
    expect(root.querySelector('a[href*="previous"]')).toBeNull()
    expect(root.querySelector('textarea')?.value).toBe('再提一个问题')
  })

  it('购买回执的技能不符时核对账户，不声称已增加次数', async () => {
    api.purchaseSkill.mockResolvedValue(ok({ skillId: 'death_shield' }))
    await mount()
    button('购买一次', card('行为扫描')).click()
    await nextTick()
    button('确认购买').click()
    await settle()
    expect(root.textContent).toContain('结果未确认')
    expect(root.textContent).not.toContain('购买成功')
    expect(api.purchaseSkill).toHaveBeenCalledTimes(1)
    expect(api.getSkillShop).toHaveBeenCalledTimes(2)
  })

  it('质询回执缺少审核状态时不能显示已发布，保留草稿并刷新库存', async () => {
    api.getSkillShop.mockResolvedValue(snapshot(0, 0, 2))
    api.publicInquiry.mockResolvedValue(ok({ postId: 'incomplete' }))
    await mount()
    await fill('textarea', '你能再说说吗？')
    button('发布质询').click()
    await settle()
    expect(root.textContent).not.toContain('已发布')
    expect(root.textContent).toContain('结果未确认')
    expect(root.querySelector('textarea')?.value).toBe('你能再说说吗？')
    expect(api.publicInquiry).toHaveBeenCalledTimes(1)
    expect(api.getSkillShop).toHaveBeenCalledTimes(2)
  })

  it('手动对象不能留空，修剪空格不清空草稿，真正换人时清空', async () => {
    target.value = undefined
    api.getSkillShop.mockResolvedValue(snapshot(0, 0, 1))
    await mount()
    expect(root.querySelector('textarea')?.disabled).toBe(true)
    expect(root.textContent).toContain('请核对用户 ID')
    await fill('input', 'first')
    await fill('textarea', '只给第一位的提问')
    await fill('input', 'first ')
    expect(root.querySelector('textarea')?.value).toBe('只给第一位的提问')
    await fill('input', 'second')
    expect(root.querySelector('textarea')?.value).toBe('')
    expect(button('发布质询').disabled).toBe(true)
    expect(api.publicInquiry).not.toHaveBeenCalled()
  })

  it('确认扣款后库存刷新失败保留回执，恢复前不能继续购买', async () => {
    api.getSkillShop.mockResolvedValueOnce(snapshot()).mockRejectedValueOnce(new Error('offline'))
      .mockResolvedValue(snapshot(70, 1))
    api.purchaseSkill.mockImplementation(async (_, key) => ok(order(key)))
    await mount()
    button('购买一次', card('行为扫描')).click()
    await nextTick()
    button('确认购买').click()
    await settle()
    expect(card('行为扫描').textContent).toContain('购买成功')
    expect(button('购买一次', card('行为扫描')).disabled).toBe(true)
    expect(root.textContent).toContain('余额和库存可能已变化')
    button('重试').click()
    await settle()
    expect(root.textContent).toContain('70 积分')
    expect(api.purchaseSkill).toHaveBeenCalledTimes(1)
  })

  it('显示本人库存、差额与自动使用的护盾，确认前不扣款，双击只买一次', async () => {
    api.getSkillShop.mockResolvedValueOnce(snapshot(70)).mockResolvedValue(snapshot(40, 1))
    const finish = delay(api.purchaseSkill)
    await mount()
    expect(root.textContent).toContain('小北')
    expect(root.innerHTML).not.toContain('private-user')
    expect(card('免死护盾').textContent).toContain('自动')
    expect(button('还差 10 分', card('公开质询')).disabled).toBe(true)
    button('购买一次', card('行为扫描')).click()
    await nextTick()
    expect(api.purchaseSkill).not.toHaveBeenCalled()
    expect(card('行为扫描').textContent).toContain('扣除 30 积分')
    button('取消').click()
    await nextTick()
    expect(api.purchaseSkill).not.toHaveBeenCalled()
    button('购买一次', card('行为扫描')).click()
    await nextTick()
    const confirm = button('确认购买')
    confirm.click()
    confirm.click()
    await nextTick()
    expect(api.purchaseSkill).toHaveBeenCalledExactlyOnceWith('behavior_scan',
      expect.stringMatching(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/))
    finish(ok(order(api.purchaseSkill.mock.calls[0][1])))
    await settle()
    expect(api.getSkillShop).toHaveBeenCalledTimes(2)
    expect(root.textContent).toContain('40 积分')
    expect(card('行为扫描').textContent).toContain('可用 1 次')
    expect(api.behaviorScan).not.toHaveBeenCalled()
  })

  it('多份库存逐次扫描，最后一份用完仍看得到空结果', async () => {
    api.getSkillShop.mockResolvedValueOnce(snapshot(0, 2)).mockResolvedValueOnce(snapshot(0, 1)).mockResolvedValue(snapshot(0))
    api.behaviorScan.mockResolvedValueOnce(ok([{ word: '讨论', count: 7 }])).mockResolvedValueOnce(ok([]))
    await mount()
    button('扫描一次').click()
    await settle()
    expect(api.behaviorScan).toHaveBeenCalledExactlyOnceWith('private-user')
    expect(card('行为扫描').textContent).toContain('讨论')
    expect(button('怀疑是 AI？', card('行为扫描'))).toBeDefined()
    expect(api.accuseUser).not.toHaveBeenCalled()
    expect(card('行为扫描').textContent).toContain('7 次')
    expect(card('行为扫描').textContent).toContain('可用 1 次')
    button('扫描一次').click()
    await settle()
    expect(card('行为扫描').textContent).toContain('近 7 天没有可统计的公开发言')
    expect(card('行为扫描').textContent).not.toContain('扫描一次')
    expect(card('行为扫描').textContent).not.toContain('讨论')
  })

  it('质询被拦截时保留输入，待审回执不显示已发布，可打开帖子', async () => {
    api.getSkillShop.mockResolvedValueOnce(snapshot(0, 0, 1)).mockResolvedValue(snapshot(0))
    api.publicInquiry.mockResolvedValueOnce({ success: false, code: 'BLOCKED_CONTENT', message: '请修改质询内容后再发布' })
      .mockResolvedValueOnce(ok({ postId: 'p99', state: 'pending_review' }))
    await mount()
    expect(button('发布质询').disabled).toBe(true)
    await fill('textarea', '   你的观点是什么？ ')
    button('发布质询').click()
    await settle()
    expect(root.textContent).toContain('请修改质询内容')
    expect(root.querySelector('textarea')?.value).toContain('你的观点是什么？')
    expect(api.publicInquiry).toHaveBeenCalledExactlyOnceWith('private-user', '你的观点是什么？')
    await fill('textarea', '你怎样理解这个问题？')
    button('发布质询').click()
    await settle()
    expect(root.textContent).toContain('已提交审核')
    expect(root.textContent).not.toContain('已发布')
    expect(root.querySelector('a[href*="p99"]')?.textContent).toContain('查看帖子')
    expect(root.innerHTML).not.toContain('private-user')
  })

  it('手动填写时拒绝本人，丢失库存后重新同步，不能再用', async () => {
    target.value = undefined
    api.getSkillShop.mockResolvedValueOnce(snapshot(0, 1)).mockResolvedValue(snapshot(0))
    api.behaviorScan.mockResolvedValue({ success: false, code: 'SKILL_NOT_OWNED' })
    await mount()
    await fill('input', ' buyer ')
    expect(button('扫描一次').disabled).toBe(true)
    expect(root.textContent).toContain('自己')
    await fill('input', ' other ')
    button('扫描一次').click()
    await settle()
    expect(api.behaviorScan).toHaveBeenCalledExactlyOnceWith('other')
    expect(card('行为扫描').textContent).toContain('次数不足')
    expect(card('行为扫描').textContent).not.toContain('扫描一次')
  })

  it('首次加载失败可重试，购买超时只重读账户，不重放扣款', async () => {
    api.getSkillShop.mockRejectedValueOnce(new Error('bad')).mockResolvedValueOnce(snapshot()).mockResolvedValue(snapshot(70, 1))
    api.purchaseSkill.mockRejectedValue(new Error('secret'))
    await mount()
    expect(root.textContent).not.toContain('0 积分')
    button('重试').click()
    await settle()
    button('购买一次', card('行为扫描')).click()
    await nextTick()
    button('确认购买').click()
    await settle()
    expect(root.textContent).toContain('结果未确认')
    expect(root.textContent).not.toContain('secret')
    expect(root.textContent).toContain('70 积分')
    expect(api.purchaseSkill).toHaveBeenCalledTimes(1)
  })

  it('切换作者后丢弃旧词云、输入和回执，刷新令牌时保留当前输入', async () => {
    api.getSkillShop.mockResolvedValue(snapshot(100, 1, 1))
    const finish = delay(api.behaviorScan)
    await mount()
    await fill('textarea', '本次草稿')
    auth.applyAuthSession(token('buyer') + '2', true)
    await settle()
    expect(root.querySelector('textarea')?.value).toBe('本次草稿')
    button('扫描一次').click()
    await nextTick()
    target.value = { id: 'other', label: '西西' }
    await settle()
    finish(ok([{ word: '旧结果', count: 77 }]))
    await settle()
    expect(root.textContent).toContain('西西')
    expect(root.textContent).not.toContain('旧结果')
    expect(root.querySelector('textarea')?.value).toBe('')
    expect(api.getSkillShop).toHaveBeenCalledTimes(2)
  })

  it('重新登录不会接受上次会话的支付回执或为新身份发起刷新', async () => {
    const finish = delay(api.purchaseSkill)
    await mount()
    button('购买一次', card('行为扫描')).click()
    await nextTick()
    button('确认购买').click()
    await nextTick()
    api.getSkillShop.mockResolvedValue(snapshot(9))
    auth.applyAuthSession(token('buyer'))
    await settle()
    finish(ok(order(api.purchaseSkill.mock.calls[0][1])))
    await settle()
    expect(api.getSkillShop).toHaveBeenCalledTimes(2)
    expect(root.textContent).toContain('9 积分')
    expect(root.textContent).not.toContain('购买成功')
  })
})

describe('购买核对与历史', () => {
  it('请求超时后只读核对同一订单，已到账时同步库存和余额', async () => {
    api.purchaseSkill.mockRejectedValue(new Error('timeout'))
    api.getSkillOrder.mockImplementation(async key => ok(order(key)))
    api.getSkillShop.mockResolvedValueOnce(snapshot()).mockResolvedValue(snapshot(70, 1))
    await mount()
    await buyScan()
    expect(api.purchaseSkill).toHaveBeenCalledTimes(1)
    expect(api.getSkillOrder).toHaveBeenCalledExactlyOnceWith(api.purchaseSkill.mock.calls[0][1])
    expect(root.textContent).toContain('购买成功')
    expect(root.textContent).toContain('70 积分')
    expect(card('行为扫描').textContent).toContain('可用 1 次')
    expect(api.getSkillOrders).not.toHaveBeenCalled()
    expect(root.textContent).not.toContain('重试原单')
  })

  it('重新打开时保留未查到的原单，只有再次确认才提交，下一次购买另用新号', async () => {
    api.purchaseSkill.mockRejectedValueOnce(new Error('lost'))
      .mockImplementation(async (_, key) => ok(order(key)))
    await mount()
    await buyScan()
    const key = api.purchaseSkill.mock.calls[0][1]
    expect(card('行为扫描').textContent).toContain('结果未确认')
    expect(card('行为扫描').textContent).not.toContain('购买一次')
    expect(button('购买一次', card('公开质询')).disabled).toBe(false)
    expect(JSON.parse(savedOrders()).orders).toEqual([{ skillId: 'behavior_scan', orderId: key }])
    expect(savedOrders()).not.toContain('private-user')
    app.unmount()
    auth.applyAuthSession(token('buyer') + '2', true)
    await mount()
    expect(api.getSkillOrder.mock.calls).toEqual([[key], [key]])
    button('核对订单').click()
    await settle()
    expect(api.getSkillOrder.mock.calls).toEqual([[key], [key], [key]])
    button('重试原单').click()
    await nextTick()
    expect(root.textContent).toContain('若上次未扣款')
    expect(api.purchaseSkill).toHaveBeenCalledTimes(1)
    button('取消').click()
    await nextTick()
    button('重试原单').click()
    await nextTick()
    button('确认重试').click()
    await settle()
    expect(api.purchaseSkill.mock.calls).toEqual([['behavior_scan', key], ['behavior_scan', key]])
    expect(root.textContent).toContain('购买成功')
    expect(root.textContent).not.toContain('重试原单')
    await buyScan()
    expect(api.purchaseSkill.mock.calls[2][1]).not.toBe(key)
    expect(api.getSkillOrder).toHaveBeenCalledTimes(3)
  })

  it('回执对应其他订单且查询失败时保留核对入口，不允许直接重试或声称增加次数', async () => {
    api.purchaseSkill.mockResolvedValue(ok(order(otherKey)))
    api.getSkillOrder.mockRejectedValueOnce(new Error('timeout'))
      .mockImplementation(async key => ok(order(key, 'used')))
    await mount()
    await buyScan()
    expect(root.textContent).not.toContain('购买成功')
    expect(root.textContent).not.toContain('重试原单')
    button('核对订单').click()
    await settle()
    expect(card('行为扫描').textContent).toContain('已使用')
    expect(card('行为扫描').textContent).not.toContain('增加')
    expect(api.purchaseSkill).toHaveBeenCalledTimes(1)
  })

  it('本人待发订单从余额接口恢复，发货前仅能核对，发货后显示次数', async () => {
    const state = snapshot(0, 0, 0, 0)
    api.getSkillShop.mockResolvedValueOnce(ok({ ...state.data as object, pendingOrder: order(orderKey, 'processing') }))
      .mockResolvedValue(snapshot(0, 1, 0, 0))
    api.getSkillOrder.mockResolvedValue(ok(order(orderKey)))
    await mount()
    expect(card('行为扫描').textContent).toContain('正在发放')
    expect(root.textContent).not.toContain('指认命中')
    expect(root.textContent).not.toContain('扫描一次')
    expect(root.textContent).not.toContain('重试原单')
    button('核对订单').click()
    await settle()
    expect(api.getSkillOrder).toHaveBeenCalledExactlyOnceWith(orderKey)
    expect(card('行为扫描').textContent).toContain('可用 1 次')
    expect(api.purchaseSkill).not.toHaveBeenCalled()
  })

  it('待发时只在可见且空闲的页面核对，到账后自动刷新一次并停止，保留质询草稿', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
    const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden')
    const state = snapshot(70, 0, 1)
    api.getSkillShop.mockResolvedValueOnce(ok({ ...state.data as object, pendingOrder: order(orderKey, 'processing') }))
      .mockResolvedValue(snapshot(70, 1, 1))
    api.getSkillOrder.mockResolvedValueOnce(ok(order(orderKey, 'processing'))).mockResolvedValue(ok(order(orderKey)))
    await mount()
    await fill('textarea', '请保留草稿')
    expect(card('行为扫描').textContent).toContain(orderKey)
    await vi.advanceTimersByTimeAsync(20_000)
    expect(api.getSkillOrder).not.toHaveBeenCalled()
    visibility.mockReturnValue('visible')
    button('再买一次', card('免死护盾')).click()
    await vi.advanceTimersByTimeAsync(10_000)
    expect(api.getSkillOrder).not.toHaveBeenCalled()
    button('取消').click()
    await vi.advanceTimersByTimeAsync(10_000)
    expect(card('行为扫描').textContent).toContain('正在发放')
    expect(api.getSkillShop).toHaveBeenCalledTimes(1)
    await vi.advanceTimersByTimeAsync(60_000)
    expect(card('行为扫描').textContent).toContain('可用 1 次')
    expect(root.querySelector('textarea')?.value).toBe('请保留草稿')
    expect(api.getSkillOrder.mock.calls).toEqual([[orderKey], [orderKey]])
    expect(api.getSkillShop).toHaveBeenCalledTimes(2)
    expect(api.purchaseSkill).not.toHaveBeenCalled()
  })

  it('自动核对次数有上限，手动核对始终可用，不会把超时当成请款失败', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible')
    api.getSkillShop.mockResolvedValue(ok({ ...snapshot(70).data as object, pendingOrder: order(orderKey, 'processing') }))
    api.getSkillOrder.mockRejectedValue(new Error('offline'))
    await mount()
    await vi.advanceTimersByTimeAsync(180_000)
    expect(api.getSkillOrder).toHaveBeenCalledTimes(6)
    expect(root.textContent).not.toContain('重试原单')
    button('核对订单').click()
    await settle()
    expect(api.getSkillOrder).toHaveBeenCalledTimes(7)
    expect(api.purchaseSkill).not.toHaveBeenCalled()
  })

  it('迟到的自动核对结果不能清掉新会话的同号订单', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] })
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible')
    const pending = order(orderKey, 'processing')
    api.getSkillShop.mockResolvedValueOnce(ok({ ...snapshot(70).data as object, pendingOrder: pending }))
      .mockResolvedValue(ok({ ...snapshot(40).data as object, pendingOrder: { ...pending, balanceAfter: 40 } }))
    const finish = delay(api.getSkillOrder)
    await mount()
    await vi.advanceTimersByTimeAsync(10_000)
    expect(api.getSkillOrder).toHaveBeenCalledTimes(1)
    auth.applyAuthSession(token('other'))
    await settle()
    finish(ok(order(orderKey)))
    await settle()
    expect(root.textContent).toContain('40 积分')
    expect(root.textContent).toContain('正在发放')
    expect(root.textContent).not.toContain('购买成功')
    expect(api.getSkillShop).toHaveBeenCalledTimes(2)
  })

  it('不完整的回执和异常时间不会被认作有效订单，账单修复后可重试', async () => {
    target.value = undefined
    api.getSkillOrders.mockResolvedValueOnce(ok({ items: [{ ...order(orderKey), purchasedAtUtc: 'invalid' }] }))
    api.purchaseSkill.mockImplementation(async (_, key) => ok({ orderId: key, skillId: 'behavior_scan', status: 'available' }))
    await mount()
    expect(root.textContent).toContain('暂时无法读取购买记录')
    button('重试').click()
    await settle()
    expect(root.textContent).toContain('暂无购买记录')
    await buyScan()
    expect(root.textContent).not.toContain('购买成功')
    expect(root.textContent).toContain('结果未确认')
  })

  it('别处同款技能正在发放时先显示待发订单，到账后本页仍只能重试先前的原单', async () => {
    const state = snapshot(70)
    api.purchaseSkill.mockRejectedValueOnce(new Error('not sent')).mockImplementation(async (_, key) => ok(order(key)))
    api.getSkillShop.mockResolvedValueOnce(snapshot())
      .mockResolvedValueOnce(ok({ ...state.data as object, pendingOrder: order(otherKey, 'processing') }))
      .mockResolvedValue(snapshot(70, 1))
    await mount()
    await buyScan()
    const key = api.purchaseSkill.mock.calls[0][1]
    expect(card('行为扫描').textContent).toContain('正在发放')
    expect(card('行为扫描').textContent).toContain(otherKey)
    expect(root.textContent).not.toContain('重试原单')
    expect(savedOrders()).toContain(key)
    expect(savedOrders()).not.toContain(otherKey)
    api.getSkillOrder.mockImplementation(async id => id === otherKey ? ok(order(otherKey))
      : { success: false, code: 'ORDER_NOT_FOUND' })
    button('核对订单').click()
    await settle()
    expect(card('行为扫描').textContent).toContain('可用 1 次')
    expect(card('行为扫描').textContent).toContain(key)
    expect(card('行为扫描').textContent).not.toContain('购买成功')
    button('重试原单').click()
    await nextTick()
    button('确认重试').click()
    await settle()
    expect(api.purchaseSkill.mock.calls).toEqual([['behavior_scan', key], ['behavior_scan', key]])
  })

  it('已确认其他技能的购买不会丢掉未核对的订单，也不向其他用户展示它', async () => {
    api.purchaseSkill.mockRejectedValueOnce(new Error('offline'))
      .mockImplementation(async (skillId, key) => ok({ ...order(key), skillId, name: '公开质询', price: 80, balanceAfter: 20 }))
    api.getSkillOrder.mockRejectedValue(new Error('offline'))
    await mount()
    await buyScan()
    const key = api.purchaseSkill.mock.calls[0][1]
    button('购买一次', card('公开质询')).click()
    await nextTick()
    button('确认购买').click()
    await settle()
    expect(card('公开质询').textContent).toContain('购买成功')
    expect(card('行为扫描').textContent).toContain(key)
    expect(root.textContent).not.toContain('重试原单')
    app.unmount()
    auth.applyAuthSession(token('newbuyer'))
    await mount()
    expect(api.getSkillOrder.mock.calls).toEqual([[key], [key]])
    expect(root.textContent).not.toContain(key)
    expect(savedOrders()).not.toContain(key)
  })

  it('明确余额不足清除原单并提示最新差额，不自动查单', async () => {
    api.purchaseSkill.mockResolvedValue({ success: false, code: 'INSUFFICIENT_BALANCE' })
    api.getSkillShop.mockResolvedValueOnce(snapshot()).mockResolvedValue(snapshot(5))
    await mount()
    await buyScan()
    expect(card('行为扫描').textContent).toContain('积分不足')
    expect(button('还差 25 分', card('行为扫描')).disabled).toBe(true)
    expect(api.getSkillOrder).not.toHaveBeenCalled()
  })

  it('商店关闭时静默恢复出不同身份，也不能恢复或重试前一人的原单', async () => {
    api.purchaseSkill.mockRejectedValue(new Error('offline'))
    await mount()
    await buyScan()
    const key = api.purchaseSkill.mock.calls[0][1]
    expect(savedOrders()).toContain(key)
    app.unmount()
    auth.applyAuthSession(token('other'), true)
    await mount()
    expect(api.getSkillOrder.mock.calls).toEqual([[key]])
    expect(root.textContent).not.toContain('重试原单')
    expect(savedOrders()).not.toContain(key)
  })

  it('换账号后不查询上一人的订单，不接收延迟核对结果', async () => {
    api.purchaseSkill.mockRejectedValue(new Error('lost'))
    const finish = delay(api.getSkillOrder)
    await mount()
    await buyScan()
    const key = api.purchaseSkill.mock.calls[0][1]
    api.getSkillShop.mockResolvedValue(snapshot(8))
    auth.applyAuthSession(token('other'))
    await settle()
    finish(ok(order(key)))
    await settle()
    expect(api.getSkillOrder).toHaveBeenCalledExactlyOnceWith(key)
    expect(api.getSkillShop).toHaveBeenCalledTimes(2)
    expect(root.textContent).not.toContain('购买成功')
    expect(root.textContent).not.toContain('重试原单')
    expect(root.textContent).toContain('8 积分')
    expect(savedOrders()).not.toContain(key)
  })

  it('独立商店显示成交价、原余额和使用状态，追加失败时保留首屏，重试使用原游标', async () => {
    target.value = undefined
    api.getSkillOrders.mockResolvedValueOnce(ok({ items: [order(orderKey)], nextCursor: orderKey }))
      .mockRejectedValueOnce(new Error('offline'))
      .mockResolvedValueOnce(ok({ items: [order(otherKey, 'used')] }))
    await mount()
    const history = root.querySelector('[aria-label="购买记录"]')!
    expect(history.textContent).toContain('行为扫描')
    expect(history.textContent).toContain('30 积分')
    expect(history.textContent).toContain('余额 70')
    expect(history.textContent).toContain('可使用')
    expect(history.textContent).toContain(orderKey)
    expect(history.querySelector('time')?.dateTime).toBe(order(orderKey).purchasedAtUtc)
    button('加载更多').click()
    await settle()
    expect(history.textContent).toContain(orderKey)
    expect(button('购买一次', card('行为扫描')).disabled).toBe(false)
    button('重试').click()
    await settle()
    expect(api.getSkillOrders.mock.calls).toEqual([[undefined], [orderKey], [orderKey]])
    expect(history.textContent).toContain('已使用')
    expect(history.textContent).toContain(otherKey)
    expect(history.textContent).not.toContain('加载更多')
  })

  it('购买和使用后刷新最新状态，重新登录不接受旧账号历史', async () => {
    target.value = undefined
    api.purchaseSkill.mockImplementation(async (_, key) => ok(order(key)))
    api.getSkillShop.mockResolvedValueOnce(snapshot()).mockResolvedValueOnce(snapshot(70, 1))
      .mockResolvedValue(snapshot(70))
    api.getSkillOrders.mockResolvedValueOnce(ok({ items: [] }))
      .mockImplementationOnce(async () => ok({ items: [order(api.purchaseSkill.mock.calls[0][1])] }))
    await mount()
    expect(root.textContent).toContain('暂无购买记录')
    await buyScan()
    expect(root.textContent).toContain('可使用')
    const finish = delay(api.getSkillOrders)
    api.behaviorScan.mockResolvedValue(ok([]))
    await fill('input', 'other')
    button('扫描一次').click()
    await settle()
    expect(api.getSkillOrders).toHaveBeenCalledTimes(3)
    auth.applyAuthSession(token('next'))
    await settle()
    finish(ok({ items: [order(orderKey, 'used')] }))
    await settle()
    expect(root.textContent).toContain('暂无购买记录')
    expect(root.textContent).not.toContain(orderKey)
    expect(root.textContent).not.toContain('已使用')
  })
})

describe('积分流水', () => {
  const item = { type: 'skill_purchase:behavior_scan', delta: -30, balanceAfter: 70, occurredAtUtc: '2026-01-01T00:00:00Z' }
  it('新用户没有流水时能看到积分来源和讨论入口', async () => {
    api.getPointsBalance.mockResolvedValue(ok({ balance: 0 }))
    api.getPointsHistory.mockResolvedValue(ok([]))
    await mount(PointsPanel)
    expect(root.textContent).toContain('侦探赛季')
    expect(root.textContent).toContain('暂无积分流水')
    expect(root.textContent).toContain('指认命中')
    expect(root.querySelector('a[href*="home"]')?.textContent).toContain('去论坛')
  })

  it('首屏展示业务名称，追加失败保留原流水，重试同页不浮动', async () => {
    api.getPointsBalance.mockResolvedValue(ok({ balance: 70 }))
    api.getPointsHistory.mockResolvedValueOnce(ok(Array.from({ length: 10 }, () => item)))
      .mockRejectedValueOnce(new Error('timeout')).mockResolvedValueOnce(ok([{ ...item, type: 'monthly_decay' }]))
    await mount(PointsPanel)
    expect(root.textContent).toContain('行为扫描')
    expect(root.textContent).not.toContain('skill_purchase:')
    expect(api.getPointsHistory).toHaveBeenCalledWith(1, 10)
    button('加载更多').click()
    await settle()
    expect(root.textContent).toContain('行为扫描')
    button('重试').click()
    await settle()
    expect(api.getPointsHistory.mock.calls).toEqual([[1, 10], [2, 10], [2, 10]])
    expect(root.textContent).toContain('月度衰减')
    expect(root.textContent).not.toContain('加载更多')
  })

  it('切换账号时延迟返回的明细不能覆盖新账户', async () => {
    api.getPointsBalance.mockResolvedValueOnce(ok({ balance: 70 })).mockResolvedValue(ok({ balance: 3 }))
    const finish = delay(api.getPointsHistory)
    api.getPointsHistory.mockResolvedValue(ok([]))
    await mount(PointsPanel)
    auth.applyAuthSession(token('other'))
    await settle()
    finish(ok([item]))
    await settle()
    expect(root.textContent).toContain('3 积分')
    expect(root.textContent).not.toContain('行为扫描')
    expect(root.textContent).toContain('暂无积分流水')
  })
})
