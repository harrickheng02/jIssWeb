import { computed, ref } from 'vue'
import { getSkillOrder, purchaseSkill, type SkillOrder } from '@/api/accounting'
import { generationKey } from '@/stores/auth'

type Attempt = {
  skillId: string
  orderId: string
  state: 'unconfirmed' | 'missing' | 'processing'
  price?: number
}
type SessionCheck = () => boolean

const storageKey = 'jissweb.skills.unconfirmed'
const orderKey = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/

export function isSkillOrder(value?: SkillOrder | null): value is SkillOrder {
  return !!value && typeof value.orderId === 'string' && orderKey.test(value.orderId)
    && typeof value.skillId === 'string' && !!value.skillId && typeof value.name === 'string' && !!value.name
    && Number.isInteger(value.price) && value.price > 0
    && Number.isInteger(value.balanceAfter) && value.balanceAfter >= 0
    && typeof value.purchasedAtUtc === 'string' && Number.isFinite(Date.parse(value.purchasedAtUtc))
    && ['processing', 'available', 'used'].includes(value.status)
}

function newOrderId() {
  if (crypto.randomUUID) return crypto.randomUUID()
  // 局域网 HTTP 环境可能没有 randomUUID。
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  bytes[6] = (bytes[6] & 15) | 64
  bytes[8] = (bytes[8] & 63) | 128
  const hex = Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('')
  return [hex.slice(0, 8), hex.slice(8, 12), hex.slice(12, 16), hex.slice(16, 20), hex.slice(20)].join('-')
}

export function useSkillOrders(report: (skillId: string, text: string, error?: boolean) => void) {
  const submitted = ref<Record<string, Attempt>>({})
  // 其他设备的待发订单优先展示，但不能覆盖本页的待核对号码或被当作本页订单重试。
  const elsewhere = ref<Attempt>()
  const attempts = computed(() => elsewhere.value
    ? { ...submitted.value, [elsewhere.value.skillId]: elsewhere.value }
    : submitted.value)

  // 只保存本次登录、本标签页的待核对号码。重新打开时必须重新查单，不能信任暂存状态。
  function restore() {
    submitted.value = {}
    elsewhere.value = undefined
    try {
      const raw = sessionStorage.getItem(storageKey)
      if (!raw) return
      const saved = JSON.parse(raw)
      if (!saved?.generation || saved.generation !== sessionStorage.getItem(generationKey) || !Array.isArray(saved.orders)) {
        sessionStorage.removeItem(storageKey)
        return
      }
      for (const entry of saved.orders) {
        if (!['behavior_scan', 'death_shield', 'public_inquiry'].includes(entry?.skillId)
          || typeof entry.orderId !== 'string' || !orderKey.test(entry.orderId)) continue
        submitted.value[entry.skillId] = { skillId: entry.skillId, orderId: entry.orderId, state: 'unconfirmed' }
      }
    } catch { /* 暂存损坏不影响读取本人库存和已成交记录。 */ }
  }

  function save() {
    try {
      const generation = sessionStorage.getItem(generationKey)
      const orders = Object.values(submitted.value).map(({ skillId, orderId }) => ({ skillId, orderId }))
      if (generation && orders.length) sessionStorage.setItem(storageKey, JSON.stringify({ generation, orders }))
      else sessionStorage.removeItem(storageKey)
    } catch { /* 存储不可用时仍在本页保留原单。 */ }
  }

  function accept(attempt: Attempt, order?: SkillOrder) {
    if (!isSkillOrder(order) || order.orderId !== attempt.orderId || order.skillId !== attempt.skillId) return
    if (order.status === 'processing') {
      attempt.state = 'processing'
      attempt.price = order.price
    } else if (order.status === 'used' || order.status === 'available') {
      if (attempt === elsewhere.value) elsewhere.value = undefined
      else {
        delete submitted.value[attempt.skillId]
        save()
      }
      if (attempts.value[attempt.skillId]) return
      report(attempt.skillId, order.status === 'used' ? '该订单已发放，技能已使用。' : '购买成功，已增加 1 次。')
    }
  }

  function observePending(order?: SkillOrder | null) {
    if (!isSkillOrder(order) || order.status !== 'processing') {
      elsewhere.value = undefined
      return
    }
    const local = submitted.value[order.skillId]
    if (local?.orderId === order.orderId) {
      elsewhere.value = undefined
      accept(local, order)
    } else if (elsewhere.value?.orderId !== order.orderId) {
      elsewhere.value = { skillId: order.skillId, orderId: order.orderId, state: 'processing', price: order.price }
    }
  }

  async function verifyOne(attempt: Attempt, valid: SessionCheck) {
    const previous = attempt.state
    try {
      const result = await getSkillOrder(attempt.orderId)
      if (!valid() || attempts.value[attempt.skillId] !== attempt) return false
      if (result.success) accept(attempt, result.data)
      else if (result.code === 'ORDER_NOT_FOUND') {
        if (attempt === elsewhere.value) elsewhere.value = undefined
        else attempt.state = 'missing'
      }
      return attempts.value[attempt.skillId] !== attempt || previous !== attempt.state
    } catch {
      // 网络错误不等于未购买。
      return false
    }
  }

  function verify(valid: SessionCheck) {
    return Promise.all(Object.values(attempts.value).map(attempt => verifyOne(attempt, valid)))
  }

  async function buy(skillId: string, valid: SessionCheck) {
    const original = attempts.value[skillId]
    if (original && original.state !== 'missing') return
    submitted.value[skillId] = { skillId, orderId: original?.orderId ?? newOrderId(), state: 'unconfirmed' }
    const attempt = attempts.value[skillId]
    save()
    try {
      const result = await purchaseSkill(skillId, attempt.orderId)
      if (!valid()) return
      if (result.success) {
        accept(attempt, result.data)
      } else if (['INSUFFICIENT_BALANCE', 'INVALID_SKILL', 'INVALID_ORDER_ID', 'ORDER_SKILL_MISMATCH'].includes(result.code ?? '')) {
        delete submitted.value[skillId]
        save()
        report(skillId, result.code === 'INSUFFICIENT_BALANCE' ? '积分不足，请查看最新余额。'
          : result.message || '购买未完成，请核对购买记录。', true)
      }
    } catch { /* 没有可靠回执，由商店刷新时只读核对。 */ }
  }

  return { attempts, restore, observePending, verify, verifyOne, buy }
}
