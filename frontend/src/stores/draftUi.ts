import { defineStore } from 'pinia'
import { ref, watch } from 'vue'
import { getMyDrafts } from '@/api/clients'
import { useAuthStore } from '@/stores/auth'

export const useDraftUiStore = defineStore('draftUi', () => {
  const auth = useAuthStore()
  const badgeCount = ref(0)
  let request = 0

  async function refreshBadgeFromServer() {
    const version = auth.sessionVersion
    if (!auth.sub || !auth.isCurrentSession(version)) return
    const id = ++request
    const current = () => id === request && auth.isCurrentSession(version)
    try {
      const res = await getMyDrafts(1, 1)
      if (current()) badgeCount.value = res.success && res.data ? res.data.totalCount : 0
    } catch {
      if (current()) badgeCount.value = 0
    }
  }

  function clearBadge() {
    request++
    badgeCount.value = 0
  }

  watch(() => auth.sessionVersion, clearBadge, { flush: 'sync' })

  return { badgeCount, refreshBadgeFromServer, clearBadge }
})
