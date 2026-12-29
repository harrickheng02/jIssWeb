import { computed, onScopeDispose, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { reactToReminder, type ReminderReaction } from '@/api/discussionReminders'
import { useCurrentUser } from '@/composables/useCurrentUser'
import { useAuthStore } from '@/stores/auth'
import {
  listForumNotifications,
  markAllForumNotificationsRead,
  markForumNotificationCategoryRead,
  markForumNotificationRead,
  type ForumNotificationItem,
  type NotificationCategory,
  type NotificationUnreadCounts,
} from '@/api/clients'

export const notificationTabs: { key: NotificationCategory; label: string }[] = [
  { key: 'all', label: '全部' },
  { key: 'replies', label: '回复' },
  { key: 'inquiries', label: '质询' },
  { key: 'rewards', label: '奖励' },
  { key: 'system', label: '系统' },
]
const pageSize = 20

function validCounts(counts: NotificationUnreadCounts | undefined, category: NotificationCategory) {
  // 老服务可能忽略分类参数并返回全部消息。只有全部列表兼容不带分类计数的响应。
  if (!counts) return category === 'all'
  return notificationTabs.every(({ key }) => Number.isSafeInteger(counts[key]) && counts[key] >= 0)
}

export function useNotificationCenter() {
  const auth = useAuthStore()
  const { captureUnreadUpdate } = useCurrentUser()
  const owner = auth.sub
  const route = useRoute()
  const viewPath = route.path
  const router = useRouter()
  // 仅省略分类才默认展示全部。旧链接或重复参数不能扩大批量操作范围。
  const active = computed(() => route.query.category === undefined
    ? notificationTabs[0] : notificationTabs.find(tab => tab.key === route.query.category))
  const unreadOnly = computed(() => route.query.unread === '1')
  const page = computed(() => {
    const value = route.query.page
    return typeof value === 'string' && /^[1-9]\d{0,7}$/.test(value) ? Number(value) : 1
  })
  const totalPages = ref(1)
  const items = ref<ForumNotificationItem[]>([])
  const counts = ref<NotificationUnreadCounts>()
  const loading = ref(false)
  const loadFailed = ref(false)
  const writeFailed = ref(false)
  const reminderMessage = ref('')
  const failedReminders = ref(new Set<string>())
  const pending = ref(new Set<string>())
  const canMarkGroup = computed(() => !!active.value && !loading.value && !loadFailed.value && !pending.value.size
    && (counts.value ? counts.value[active.value.key] > 0 : items.value.some(item => !item.read)))

  let disposed = false
  let request = 0
  const sameSession = (version: number) => !!owner && auth.sub === owner && auth.isCurrentSession(version)
  const current = (version: number) => !disposed && route.path === viewPath && sameSession(version)

  function location(category: NotificationCategory, position = 1, unread = unreadOnly.value) {
    return {
      path: viewPath,
      query: {
        ...(category !== 'all' && { category }),
        ...(unread && { unread: '1' }),
        ...(position > 1 && { page: String(position) }),
      },
    }
  }

  function setUnreadOnly(value: string | number | boolean) {
    if (active.value) void router.replace(location(active.value.key, 1, value === true))
  }

  async function load() {
    const version = auth.sessionVersion
    const id = ++request
    if (!current(version) || !active.value) {
      loading.value = false
      return
    }
    const updateUnread = captureUnreadUpdate()
    const valid = () => id === request && current(version)
    const category = active.value.key
    const position = page.value
    loading.value = true
    loadFailed.value = false
    writeFailed.value = false
    try {
      const result = await listForumNotifications(position, pageSize, unreadOnly.value, category)
      if (!valid()) return
      const data = result.data
      if (!result.success || !data || !Array.isArray(data.items) || !Number.isSafeInteger(data.totalCount)
        || data.totalCount < 0 || !validCounts(data.unreadCounts, category)) {
        throw new Error('无效的通知列表')
      }
      counts.value = data.unreadCounts
      if (data.unreadCounts) updateUnread(data.unreadCounts.all)
      totalPages.value = Math.max(1, Math.ceil(data.totalCount / pageSize))
      if (position > totalPages.value) {
        // 未读末页可能刚好读完，或在另一标签页中已处理。
        await router.replace(location(category, totalPages.value))
        return
      }
      items.value = data.items
    } catch {
      if (valid()) loadFailed.value = true
    } finally {
      if (valid()) loading.value = false
    }
  }

  // 打开原帖不等待回执。回执只通知同一会话的页头和此刻仍在显示的通知页。
  async function markRead(item?: ForumNotificationItem) {
    if (!active.value) return
    const version = auth.sessionVersion
    const category = active.value.key
    const key = item ? 'item-' + item.id : 'group'
    if (!current(version) || pending.value.has(key) || item?.read || (!item && !canMarkGroup.value)) return
    const path = route.fullPath
    pending.value.add(key)
    writeFailed.value = false
    try {
      const result = item ? await markForumNotificationRead(item.id)
        : category === 'all' ? await markAllForumNotificationsRead() : await markForumNotificationCategoryRead(category)
      if (!sameSession(version)) return
      if (!result.success) throw new Error('已读操作失败')
      window.dispatchEvent(new CustomEvent('jiss-forum-notifications-changed'))
    } catch {
      if (current(version) && route.fullPath === path) writeFailed.value = true
    } finally {
      if (current(version)) pending.value.delete(key)
    }
  }

  async function react(item: ForumNotificationItem, reaction: ReminderReaction) {
    const version = auth.sessionVersion
    const path = route.fullPath
    const key = 'reminder-' + item.id
    if (!current(version) || !items.value.includes(item) || loading.value || pending.value.has(key)
      || pending.value.has('group') || pending.value.has('item-' + item.id)
      || item.type !== 'DiscussionReminder' || item.reminder?.status !== 'active'
      || (reaction.type === 'feedback' && item.reminder.feedback)) return

    pending.value.add(key)
    reminderMessage.value = ''
    failedReminders.value.delete(item.id)
    const inView = () => current(version) && route.fullPath === path
    try {
      const result = await reactToReminder(item.id, reaction)
      if (!sameSession(version)) return
      const changed = !result.success && (result.code === 'REMINDER_CHANGED' || result.code === 'NOT_FOUND')
      if (!changed && (!result.success || !result.data)) throw new Error('提交失败')
      if (inView()) {
        reminderMessage.value = changed ? '提醒状态已变化，请核对最新记录。'
          : reaction.type === 'feedback' ? '反馈已提交。' : '复核申请已提交，处理结果将在系统通知中送达。'
      }
      window.dispatchEvent(new CustomEvent('jiss-forum-notifications-changed'))
    } catch {
      if (inView()) failedReminders.value.add(item.id)
    } finally {
      if (current(version)) pending.value.delete(key)
    }
  }

  watch([active, unreadOnly, page, () => auth.sessionVersion], (_, previous) => {
    writeFailed.value = false
    reminderMessage.value = ''
    failedReminders.value.clear()
    items.value = []
    totalPages.value = 1
    if (!previous.length || previous[3] !== auth.sessionVersion) {
      counts.value = undefined
      pending.value.clear()
    }
    void load()
  }, { immediate: true })

  function onVisibilityChange() {
    if (document.visibilityState === 'visible' && !pending.value.size) void load()
  }
  // 可能已通过浏览器后退重新挂载，或在新标签打开帖子而仍停留在列表。
  window.addEventListener('jiss-forum-notifications-changed', load)
  document.addEventListener('visibilitychange', onVisibilityChange)
  onScopeDispose(() => {
    disposed = true
    window.removeEventListener('jiss-forum-notifications-changed', load)
    document.removeEventListener('visibilitychange', onVisibilityChange)
  })

  return {
    active, unreadOnly, page, totalPages, items, counts, pending, canMarkGroup,
    react, reminderMessage, failedReminders,
    loading, loadFailed, writeFailed, location, setUnreadOnly, load, markRead,
  }
}
