import { computed, onScopeDispose, ref, watch } from 'vue'
import {
  behaviorScan, getSkillShop, publicInquiry,
  type OwnedSkill, type PublicInquiryResponse, type SkillShopSnapshot, type WordCloudItem,
} from '@/api/accounting'
import { useSkillOrders } from './useSkillOrders'
import { useAuthStore } from '@/stores/auth'
import { formatForumMutedMessage } from '@/utils/forumMutedMessage'

export type SkillTarget = { id: string; label: string }
type Operation = 'buy' | 'scan' | 'ask'
type Feedback = { skillId: string; text: string; error?: boolean }

export function useSkillShop(target: () => SkillTarget | undefined) {
  const auth = useAuthStore()
  const shop = ref<SkillShopSnapshot>()
  const refreshing = ref(false)
  const loadError = ref(false)
  const confirming = ref('')
  const pending = ref<Operation>()
  const feedback = ref<Feedback>()
  const historyVersion = ref(0)
  const orders = useSkillOrders((skillId, text, error) => { feedback.value = { skillId, text, error } })
  const manualTarget = ref('')
  const question = ref('')
  const words = ref<WordCloudItem[]>()
  const receipt = ref<PublicInquiryResponse>()
  const recipient = computed(() => target()?.id ?? manualTarget.value.trim())
  const isSelf = computed(() => recipient.value !== '' && recipient.value === auth.sub)
  const busy = computed(() => refreshing.value || !!pending.value)
  const disabled = computed(() => busy.value || loadError.value)
  const canUse = computed(() => !disabled.value && !confirming.value && !!recipient.value && !isSelf.value)
  const skills = computed(() => [...(shop.value?.skills ?? [])].sort((a, b) => a.price - b.price))

  // 每个操作保存自己的会话和作者。切换后即使回到同一作者，旧请求也不能更新页面。
  let current = () => false
  watch([() => auth.sessionVersion, () => target()?.id], ([version, id], _, onCleanup) => {
    let active = true
    onCleanup(() => { active = false })
    current = () => active && auth.isCurrentSession(version) && !!auth.sub && id === target()?.id
    shop.value = undefined
    confirming.value = manualTarget.value = question.value = ''
    feedback.value = words.value = receipt.value = pending.value = undefined
    refreshing.value = loadError.value = false
    orders.restore()
    if (current()) void refresh()
  }, { immediate: true })
  onScopeDispose(() => { current = () => false })

  // 只对服务端确认已扣款的订单做短时只读核对。等待期间不锁住输入框，也不打断购买确认。
  watch(() => Object.values(orders.attempts.value).find(item => item.state === 'processing'), (order, _, onCleanup) => {
    if (!order) return
    const valid = current
    const ready = () => valid() && !disabled.value && !confirming.value && document.visibilityState !== 'hidden'
    let remaining = 6
    let running = false
    const timer = setInterval(async () => {
      if (!ready() || running) return
      if (--remaining === 0) clearInterval(timer)
      running = true
      const changed = await orders.verifyOne(order, ready)
      running = false
      if (changed && ready()) await refresh()
    }, 10_000)
    onCleanup(() => clearInterval(timer))
  })

  watch(() => manualTarget.value.trim(), () => {
    words.value = receipt.value = feedback.value = undefined
    question.value = ''
  })

  async function refresh() {
    const valid = current
    if (!valid() || refreshing.value) return
    confirming.value = ''
    refreshing.value = true
    try {
      await orders.verify(valid)
      if (!valid()) return
      const result = await getSkillShop()
      if (!valid()) return
      if (!result.success || !result.data?.skills.length) {
        loadError.value = true
        return
      }
      shop.value = result.data
      orders.observePending(result.data.pendingOrder)
      historyVersion.value++
      loadError.value = false
    } catch {
      if (valid()) loadError.value = true
    } finally {
      if (valid()) refreshing.value = false
    }
  }

  async function submit(op: Operation, skill: OwnedSkill) {
    const valid = current
    const { skillId } = skill
    if (!valid() || disabled.value || !shop.value) return
    if (op === 'buy') {
      const original = orders.attempts.value[skillId]
      if (confirming.value !== skillId || (original ? original.state !== 'missing' : shop.value.balance < skill.price)) return
    } else if (!canUse.value || !skill.owned || (op === 'ask' && !question.value.trim())) return

    pending.value = op
    feedback.value = undefined
    if (op === 'buy') {
      try {
        await orders.buy(skillId, valid)
      } finally {
        if (valid()) {
          pending.value = undefined
          await refresh()
        }
      }
      return
    }
    if (op === 'ask') receipt.value = undefined
    if (op === 'scan') words.value = undefined
    try {
      const result = op === 'scan' ? await behaviorScan(recipient.value)
        : await publicInquiry(recipient.value, question.value.trim())
      if (!valid()) return
      if (!result.success) {
        const text = result.code === 'SKILL_NOT_OWNED' ? '可用次数不足，请查看最新库存。' : formatForumMutedMessage(result)
        feedback.value = { skillId, text, error: true }
        if (result.code !== 'SKILL_NOT_OWNED') return
      } else if (op === 'scan' && Array.isArray(result.data)) {
        words.value = result.data
      } else if (op === 'ask' && result.data && 'postId' in result.data && result.data.postId?.trim() &&
          (result.data.state === 'published' || result.data.state === 'pending_review')) {
        receipt.value = result.data
        question.value = ''
      } else {
        throw new Error('缺少操作回执')
      }
    } catch {
      if (!valid()) return
      feedback.value = { skillId, text: '操作结果未确认，请先核对积分和库存，避免重复操作。', error: true }
    } finally {
      if (valid()) {
        confirming.value = ''
        pending.value = undefined
      }
    }
    if (valid()) await refresh()
  }

  return {
    shop, skills, refreshing, loadError, busy, disabled, canUse, confirming, pending,
    attempts: orders.attempts, historyVersion,
    manualTarget, question, isSelf, words, receipt, feedback, refresh, submit,
  }
}
