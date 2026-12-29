import { computed, onScopeDispose, ref, watch, type Ref } from 'vue'
import { listReceivedInquiries, type InquiryScope, type ReceivedInquiry } from '@/api/arena'
import { useAuthStore } from '@/stores/auth'

function validItem(item: ReceivedInquiry, scope: InquiryScope) {
  return typeof item?.postId === 'string' && !!item.postId && typeof item.question === 'string'
    && Number.isFinite(Date.parse(item.respondByUtc))
    && (scope === 'active' ? ['open', 'reviewing', 'locked'].includes(item.status)
      : item.status === scope || (scope === 'expired' && item.status === 'reviewing'))
}

export function useInquiryInbox(scope: Ref<InquiryScope>) {
  const auth = useAuthStore()
  const owner = auth.sub
  const items = ref<ReceivedInquiry[]>([])
  const after = ref<string>()
  const loading = ref(false)
  const failed = ref<'initial' | 'more'>()
  const now = ref(Date.now())
  let offset = 0
  let timer: number | undefined
  let current = () => false
  const visible = computed(() => scope.value === 'active'
    ? items.value.filter(item => Date.parse(item.respondByUtc) > now.value)
    : items.value)
  const hasExpired = computed(() => items.value.length > visible.value.length)

  // 以本页响应的服务端时间校准倒计时。到期时只移去已过期的行，保留当前位置和翻页游标。
  function updateClock() {
    window.clearTimeout(timer)
    now.value = Date.now() + offset
    if (!current() || scope.value !== 'active' || !visible.value.length || document.visibilityState === 'hidden') return
    const next = Date.parse(visible.value[0].respondByUtc) - now.value
    timer = window.setTimeout(updateClock, Math.min(next, 60_000))
  }

  async function load(more = false) {
    const valid = current
    if (!valid() || loading.value || (more && !after.value)) return
    loading.value = true
    failed.value = undefined
    try {
      let result = await listReceivedInquiries(scope.value, more ? after.value : undefined)
      if (!valid()) return
      // 上一页末条可能已经被隐藏。撤下旧内容，只从该分类的第一页恢复一次。
      if (more && !result.success && result.code === 'INVALID_INQUIRY_PAGE') {
        items.value = []
        after.value = undefined
        more = false
        result = await listReceivedInquiries(scope.value, undefined)
        if (!valid()) return
      }
      const data = result.data
      if (!result.success || !data || !Number.isFinite(Date.parse(data.asOfUtc)) || !Array.isArray(data.items)
        || !data.items.every(item => validItem(item, scope.value))
        || (data.nextCursor && data.nextCursor !== data.items.at(-1)?.postId)) {
        throw new Error('无效的质询列表')
      }
      offset = Date.parse(data.asOfUtc) - Date.now()
      items.value = more ? [...items.value, ...data.items] : data.items
      after.value = data.nextCursor ?? undefined
      updateClock()
    } catch {
      if (valid()) failed.value = more ? 'more' : 'initial'
    } finally {
      if (valid()) loading.value = false
    }
  }

  watch([scope, () => auth.sessionVersion], ([filter, version], _, onCleanup) => {
    let active = true
    onCleanup(() => {
      active = false
      window.clearTimeout(timer)
    })
    current = () => active && scope.value === filter && !!owner && owner === auth.sub && auth.isCurrentSession(version)
    items.value = []
    after.value = failed.value = undefined
    loading.value = false
    void load()
  }, { immediate: true })
  document.addEventListener('visibilitychange', updateClock)
  onScopeDispose(() => document.removeEventListener('visibilitychange', updateClock))

  return { visible, hasExpired, now, after, loading, failed, load }
}
