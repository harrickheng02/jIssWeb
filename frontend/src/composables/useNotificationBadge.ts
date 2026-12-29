import { computed, onMounted, onUnmounted, watch } from 'vue'
import { useAuthStore } from '@/stores/auth'
import { getForumUnreadNotificationCount } from '@/api/clients'
import { formatBadgeCount } from '@/utils/formatBadgeCount'
import { useCurrentUser } from '@/composables/useCurrentUser'

const UNREAD_POLL_MS = 60_000

/**
 * 通知未读徽标数量管理 composable（轮询 + 页面可见性刷新 + 路由切换刷新）。
 * AppHeader 通过此接口获取未读数，不直接调用 api/clients。
 */
export function useNotificationBadge(options?: {
  /** 路由切换时自动刷新（传入 router.afterEach 的返回值由调用方负责，此选项供调用方传入钩子移除函数）。 */
  onRouteChange?: (handler: () => void) => (() => void) | undefined
}) {
  const auth = useAuthStore()
  const { forumUnreadCount: unreadCount, captureUnreadUpdate } = useCurrentUser()
  const unreadBadgeValue = computed(() => formatBadgeCount(unreadCount.value, 99))

  let pollTimer: ReturnType<typeof setInterval> | undefined

  let disposed = false

  function refresh() {
    if (!auth.token) return
    const update = captureUnreadUpdate()
    void getForumUnreadNotificationCount().then((r) => {
      if (!disposed && r.success && r.data) update(r.data.count)
    }).catch(() => {
      // 网络异常保留当前账号的未读数，等待下次刷新。
    })
  }

  function startPoll() {
    stopPoll()
    if (!auth.token) return
    pollTimer = window.setInterval(refresh, UNREAD_POLL_MS)
  }

  function stopPoll() {
    if (pollTimer !== undefined) {
      window.clearInterval(pollTimer)
      pollTimer = undefined
    }
  }

  function onVisibilityChange() {
    if (document.visibilityState === 'visible') refresh()
  }

  let removeRouteHook: (() => void) | undefined

  onMounted(() => {
    // 首屏沿用个人摘要，只有轮询、路由或通知变动时才单独读取。
    startPoll()
    window.addEventListener('jiss-forum-notifications-changed', refresh)
    document.addEventListener('visibilitychange', onVisibilityChange)
    removeRouteHook = options?.onRouteChange?.(refresh)
  })

  onUnmounted(() => {
    disposed = true
    stopPoll()
    window.removeEventListener('jiss-forum-notifications-changed', refresh)
    document.removeEventListener('visibilitychange', onVisibilityChange)
    removeRouteHook?.()
    removeRouteHook = undefined
  })

  watch(
    () => auth.sub,
    (sub, previous) => {
      if (!sub) {
        stopPoll()
        return
      }
      if (!previous) refresh()
      startPoll()
    },
    { flush: 'sync' },
  )

  return {
    unreadCount,
    unreadBadgeValue,
    refresh,
  }
}
