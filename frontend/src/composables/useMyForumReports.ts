import { computed, onMounted, onScopeDispose, ref, shallowRef, watch } from 'vue'
import { useRoute, useRouter, type LocationQuery } from 'vue-router'
import {
  getMyForumReport, listMyForumReports,
  type MyReportDetail, type MyReportFilter, type MyReportItem, type MyReportPage,
} from '@/api/clients'
import { useAuthStore } from '@/stores/auth'
import { isReportId, myReportsRoute } from '@/utils/forumReportLinks'

const pageSize = 20
const filters: MyReportFilter[] = ['all', 'pending', 'processing', 'closed']

function parseQuery(query: LocationQuery) {
  const status = query.status === undefined ? 'all' : query.status
  if (status !== 'all' && status !== 'pending' && status !== 'processing' && status !== 'closed') return
  const raw = query.page === undefined ? '1' : query.page
  if (typeof raw !== 'string' || !/^[1-9]\d*$/.test(raw)) return
  const page = Number(raw)
  if ((page - 1) * pageSize > 2_147_483_647) return
  const report = query.report
  if (report !== undefined && !isReportId(report)) return
  return { status, page, report } as const
}

function validTime(value: string) {
  return typeof value === 'string' && Number.isFinite(Date.parse(value))
}

function validRow(row: MyReportItem, filter: MyReportFilter) {
  if (!isReportId(row?.id) || (row.targetType !== 'post' && row.targetType !== 'reply') ||
      !validTime(row.createdAtUtc) || (row.acknowledgedAtUtc != null && !validTime(row.acknowledgedAtUtc)) ||
      (row.handledAtUtc != null && !validTime(row.handledAtUtc))) return false
  const closed = row.status === 'resolved' || row.status === 'rejected'
  if (!closed && (row.handledAtUtc || row.status !== (row.acknowledgedAtUtc ? 'processing' : 'pending'))) return false
  return filter === 'all' || (closed ? filter === 'closed' : filter === row.status)
}

function validPage(data: MyReportPage, page: number, filter: MyReportFilter) {
  const { counts, items, totalCount } = data
  if (!counts || !filters.every(k => Number.isSafeInteger(counts[k]) && counts[k] >= 0) ||
      counts.all !== counts.pending + counts.processing + counts.closed || counts[filter] !== totalCount) return false
  const expected = Math.min(pageSize, Math.max(0, totalCount - (page - 1) * pageSize))
  return data.page === page && data.pageSize === pageSize && Array.isArray(items) && items.length === expected &&
    items.every(row => validRow(row, filter))
}

export function useMyForumReports() {
  const route = useRoute()
  const router = useRouter()
  const auth = useAuthStore()
  const owner = auth.sub
  const path = route.path
  const query = computed(() => parseQuery(route.query))
  const result = shallowRef<MyReportPage>()
  const detail = shallowRef<MyReportDetail>()
  const loading = ref(false)
  const error = ref<'unavailable' | 'failed'>()
  const totalPages = computed(() => Math.max(1, Math.ceil((result.value?.totalCount ?? 0) / pageSize)))
  let sequence = 0

  async function load() {
    const ticket = ++sequence
    const version = auth.sessionVersion
    const target = query.value
    const current = () => ticket === sequence && route.path === path && query.value === target &&
      owner === auth.sub && auth.isCurrentSession(version)
    result.value = undefined
    detail.value = undefined
    error.value = undefined
    loading.value = false
    if (!target || !owner || !current()) return

    loading.value = true
    try {
      const { report, page, status } = target
      if (report) {
        const response = await getMyForumReport(report)
        if (!current()) return
        if (!response.success && response.code === 'REPORT_NOT_FOUND') {
          error.value = 'unavailable'
          return
        }
        const item = response.data
        // A report may have moved out of the original filter while the list was open.
        if (!response.success || !item || item.id !== report || !validRow(item, 'all') ||
            (item.reason != null && typeof item.reason !== 'string')) throw new Error('Invalid report')
        detail.value = item
        return
      }
      const response = await listMyForumReports(page, pageSize, status)
      if (!current()) return
      if (!response.success || !response.data || !validPage(response.data, page, status))
        throw new Error('Invalid report page')
      const last = Math.max(1, Math.ceil(response.data.totalCount / pageSize))
      if (page > last) {
        await router.replace(myReportsRoute(status, last))
        return
      }
      result.value = response.data
    } catch {
      if (current()) error.value = 'failed'
    } finally {
      if (current()) loading.value = false
    }
  }

  watch([query, () => auth.sessionVersion], () => { void load() }, { immediate: true })
  function refreshVisible() {
    if (document.visibilityState === 'visible') void load()
  }
  onMounted(() => document.addEventListener('visibilitychange', refreshVisible))
  onScopeDispose(() => {
    sequence++
    document.removeEventListener('visibilitychange', refreshVisible)
  })
  return { query, result, detail, totalPages, loading, error, load }
}
