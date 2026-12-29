import { computed, onScopeDispose, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { forumScopeKey } from '@/utils/forumScope'
import { useAuthStore } from '@/stores/auth'
import {
  decideReminder, listDiscussionReminders,
  type ModerationReminder, type ReminderFilter, type ReminderPage,
} from '@/api/discussionReminders'
import { reminderStatuses } from '@/constants/discussionReminders'

const pageSize = 20
export const filters: ReminderFilter[] = ['requested', 'active', 'upheld', 'withdrawn', 'all']
export const filterLabels = { ...reminderStatuses, all: '全部' }

function validPage(data: ReminderPage | undefined, status: ReminderFilter, page: number): data is ReminderPage {
  return !!data && Array.isArray(data.items) && data.page === page && data.pageSize === pageSize
    && Number.isSafeInteger(data.totalCount) && data.totalCount >= 0
    && data.items.every(item => item?.id && (status === 'all' || item.status === status))
}

export function useReminderQueue() {
  const route = useRoute()
  const router = useRouter()
  const auth = useAuthStore()
  // Renewals can change board grants or demote an administrator without switching accounts.
  const scope = computed(() => forumScopeKey(auth))
  const filter = computed(() => route.query.status === undefined ? 'requested'
    : filters.find(value => value === route.query.status))
  const page = computed(() => {
    const raw = route.query.page
    return typeof raw === 'string' && /^[1-9]\d{0,7}$/.test(raw) ? Number(raw) : 1
  })
  const rows = ref<ModerationReminder[]>([])
  const loading = ref(false)
  const error = ref('')
  const receipt = ref('')
  const failed = ref(new Set<string>())
  const busy = ref(new Set<string>())
  const total = ref(0)
  const pages = computed(() => Math.max(1, Math.ceil(total.value / pageSize)))
  let request = 0
  let query = 0
  let disposed = false
  let fallbackPage = 0

  function select(status: ReminderFilter, position = 1) {
    return router.replace({
      name: 'moderation-reminders',
      query: {
        ...(status !== 'requested' && { status }),
        ...(position > 1 && { page: String(position) }),
      },
    })
  }

  function captureScope() {
    const version = auth.sessionVersion
    const grant = scope.value
    return () => !disposed && auth.canModerate && auth.isCurrentSession(version)
      && route.name === 'moderation-reminders' && grant === scope.value
  }

  async function load(allowFallback = true) {
    const id = ++request
    const current = captureScope()
    const status = filter.value
    const position = page.value
    const valid = () => request === id && current() && filter.value === status && page.value === position
    rows.value = []
    total.value = 0
    error.value = ''
    failed.value.clear()
    loading.value = false
    if (!status || !valid()) return
    loading.value = true
    try {
      const result = await listDiscussionReminders(status, position, pageSize)
      if (!valid()) return
      if (!result.success || !validPage(result.data, status, position)) throw new Error()
      const data = result.data
      const last = Math.max(1, Math.ceil(data.totalCount / pageSize))
      if (position > last && !data.items.length) {
        if (!allowFallback) throw new Error()
        fallbackPage = last
        await select(status, last)
        return
      }
      total.value = data.totalCount
      rows.value = data.items
    } catch {
      if (valid()) error.value = '暂时无法加载交流提醒，请重试。'
    } finally {
      if (valid()) loading.value = false
    }
  }

  async function decide(row: ModerationReminder, action: 'uphold' | 'withdraw') {
    const current = captureScope()
    const view = query
    const { id, status } = row
    if (!current() || !rows.value.includes(row) || busy.value.has(id) || status === 'withdrawn'
      || (action === 'uphold' && (status !== 'requested' || row.contentState !== 'current'))) return
    busy.value.add(id)
    failed.value.delete(id)
    receipt.value = ''
    try {
      const result = await decideReminder(id, action, status)
      if (!current()) return
      if (query !== view) {
        // If the operator returned to a list containing this row, discard a stale snapshot.
        if (loading.value || rows.value.some(item => item.id === id)) await load()
        return
      }
      if (result.success && result.data?.id === id && result.data.status === (action === 'uphold' ? 'upheld' : 'withdrawn')) {
        receipt.value = action === 'uphold' ? '已维持提醒。' : '已撤销提醒。'
      } else if (result.code === 'TARGET_UNAVAILABLE') {
        receipt.value = '原文已变更或不可见，请重新核对。'
      } else if (result.code === 'REMINDER_CHANGED' || result.code === 'NOT_FOUND' || result.code === 'FORBIDDEN') {
        receipt.value = '提醒状态已变化或当前无权处理，请核对列表。'
      } else throw new Error()
      await load()
    } catch {
      if (current() && view === query) failed.value.add(id)
    } finally {
      if (current()) busy.value.delete(id)
    }
  }

  watch([filter, page, () => auth.sessionVersion, scope], (next, prev) => {
    query++
    const switched = next[2] !== prev[2] || next[3] !== prev[3]
    if (switched) busy.value.clear()
    const recovering = !switched && next[0] === prev[0] && next[1] === fallbackPage
    fallbackPage = 0
    if (!recovering) receipt.value = ''
    void load(!recovering)
  }, { immediate: true })
  onScopeDispose(() => { disposed = true })
  return { filter, page, rows, loading, error, receipt, failed, busy, total, pages, select, load, decide }
}
