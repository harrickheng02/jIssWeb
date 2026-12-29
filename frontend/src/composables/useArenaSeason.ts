import { computed, onMounted, onUnmounted, ref, shallowRef, watch } from 'vue'
import { useRoute } from 'vue-router'
import { getArenaSeason, type ArenaSeasonStatement } from '@/api/accounting'
import { useAuthStore } from '@/stores/auth'

export function useArenaSeason() {
  const auth = useAuthStore()
  const route = useRoute()
  const period = computed(() => {
    const value = route.query.period
    if (value === undefined) return 'month'
    if (typeof value !== 'string' || !/^(?:month|quarter|\d{4}-(?:0[1-9]|1[0-2]|Q[1-4]))$/.test(value)) return null
    return value
  })
  const statement = shallowRef<ArenaSeasonStatement>()
  const loading = ref(false)
  const error = ref<'invalid' | 'unavailable'>()
  const revision = ref(0)

  function refresh() {
    if (auth.sub && !loading.value) revision.value++
  }

  function onVisible() {
    if (document.visibilityState === 'visible') refresh()
  }
  onMounted(() => document.addEventListener('visibilitychange', onVisible))
  onUnmounted(() => document.removeEventListener('visibilitychange', onVisible))

  watch([() => auth.sessionVersion, period, revision], async ([version, selected], previous, onCleanup) => {
    // 仅同一会话同一周期的主动刷新可保留当前读数。
    if (version !== previous[0] || selected !== previous[1]) statement.value = undefined
    loading.value = false
    error.value = undefined
    if (!auth.sub || !auth.isCurrentSession(version)) return
    if (!selected) {
      error.value = 'invalid'
      return
    }

    const request = new AbortController()
    let timer: ReturnType<typeof setTimeout> | undefined
    const current = () => !request.signal.aborted && auth.isCurrentSession(version)
    onCleanup(() => {
      request.abort()
      clearTimeout(timer)
    })
    loading.value = true
    try {
      const result = await getArenaSeason(selected, request.signal)
      if (!current()) return
      if (!result.success || !result.data) {
        error.value = result.code === 'INVALID_SEASON' ? 'invalid' : 'unavailable'
        return
      }

      statement.value = result.data
      // 用服务端时间计算，避免本机时区、时钟偏差与长定时器溢出影响跨月。
      const now = new Date(result.data.asOfUtc)
      const next = Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + 1, 1)
      const remaining = next - now.getTime()
      if (Number.isFinite(remaining) && remaining > 0) {
        timer = setTimeout(() => {
          if (current() && document.visibilityState !== 'hidden') refresh()
        }, Math.min(remaining + 500, 2_147_483_647))
      }
    } catch {
      if (current()) error.value = 'unavailable'
    } finally {
      if (current()) loading.value = false
    }
  }, { immediate: true })

  return { period, statement, loading, error, refresh }
}
