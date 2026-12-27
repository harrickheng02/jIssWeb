import { computed, ref, watch } from 'vue'
import { defineStore } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import { getMe, type MeBundle } from '@/api/clients'

// Pinia owns this watcher across component unmounts. Token renewal for the same
// account keeps the summary, but a new account must never inherit the previous one.
const useSummaryStore = defineStore('current-user-summary', () => {
  const auth = useAuthStore()
  const data = ref<MeBundle | null>(null)
  watch(() => auth.sub, async (sub, _previous, onCleanup) => {
    data.value = null
    if (!sub) return
    let active = true
    onCleanup(() => { active = false })
    try {
      const result = await getMe()
      if (active && result.success && result.data) data.value = result.data
    } catch {
      // 信息加载失败不影响认证状态。
    }
  }, { immediate: true, flush: 'sync' })
  return { data }
})

export function useCurrentUser() {
  const auth = useAuthStore()
  const summary = useSummaryStore()
  return {
    userId: computed<string | null>(() => auth.sub),
    isLoggedIn: computed<boolean>(() => Boolean(auth.token)),
    canModerate: computed<boolean>(() => auth.canModerate),
    canAdmin: computed<boolean>(() => auth.canAdmin),
    forumRole: computed(() => auth.forumRole),
    nickname: computed(() => summary.data?.profile?.nickname ?? null),
    forumUnreadCount: computed(() => summary.data?.forum?.unreadCount ?? 0),
  }
}
