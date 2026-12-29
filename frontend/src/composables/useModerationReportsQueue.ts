import {
  listModerationForumReports,
  patchModerationForumReportStatus,
  postModReportAcknowledge,
  downloadModReportEvidence,
  getForumPost,
  getModForumReply,
  postModReportSanction,
  type ForumPostDetail,
  type ForumReportQueueItem,
  type ForumReportModStatus,
  type ModSanctionDurationPreset,
} from '@/api/clients'
import { forumScopeKey } from '@/utils/forumScope'
import { useAuthStore } from '@/stores/auth'
import { forumAuthorLabel } from '@/utils/forumPostDisplay'
import { ElMessage } from 'element-plus'
import { computed, onMounted, onScopeDispose, reactive, ref, watch } from 'vue'
import { useRouter, type RouteLocationRaw } from 'vue-router'

type ReportPreviewIdle = {
  loading: false
  title?: string
  postSnippet?: string
  replySnippet?: string
  replyState?: string
  unavailable?: string
  postDetail?: ForumPostDetail
  targetAuthorSub?: string
  targetAuthorDisplayName?: string
}

type ReportPreviewEntry = { loading: true } | ReportPreviewIdle

const statusOptions = [
  { value: '', label: '全部状态' },
  { value: 'pending', label: '待处理' },
  { value: 'rejected', label: '已驳回' },
  { value: 'resolved', label: '已处置' },
]

export function useModerationReportsQueue() {
  const router = useRouter()
  const auth = useAuthStore()

  const loading = ref(true)
  const items = ref<ForumReportQueueItem[]>([])
  const totalCount = ref(0)
  const page = ref(1)
  const pageSize = ref(20)
  const statusFilter = ref<string>('pending')
  const busyIds = reactive(new Set<string>())
  const exportBusyId = ref<string | null>(null)

  let listRequestId = 0
  let syncingPagination = false
  // 同一页可能有多张工单指向同一主帖。按帖子合并已确认的变更，保留每张工单自己的上下文。
  const confirmedByPostId = ref(new Map<string, Partial<ForumPostDetail>>())
  const expandedReportId = ref<string | null>(null)
  const previewByReportId = ref<Record<string, ReportPreviewEntry>>({})

  const sanctionDialogOpen = ref(false)
  const sanctionTargetRow = ref<ForumReportQueueItem | null>(null)
  const sanctionType = ref<'warning' | 'mute'>('mute')
  const sanctionDuration = ref<ModSanctionDurationPreset>('24h')
  const sanctionReason = ref('')
  const sanctionBusy = ref(false)

  const durationOptions: { value: ModSanctionDurationPreset; label: string }[] = [
    { value: '24h', label: '24 小时（默认）' },
    { value: '7d', label: '7 天' },
    { value: '30d', label: '30 天' },
  ]

  const canModerate = computed(() => auth.canModerate)
  const owner = auth.sub
  let disposed = false
  const scope = computed(() => forumScopeKey(auth))
  let scopeVersion = 0

  function captureScope() {
    const session = auth.sessionVersion
    const grant = scope.value
    const version = scopeVersion
    return () => !disposed && canModerate.value && auth.sub === owner && auth.isCurrentSession(session)
      && grant === scope.value && version === scopeVersion
  }

  function formatUtc(iso: string) {
    const d = new Date(iso)
    if (Number.isNaN(d.getTime())) return iso
    return d.toLocaleString('zh-CN')
  }

  function targetRoute(row: ForumReportQueueItem): RouteLocationRaw {
    if (row.targetType === 'reply') {
      return {
        name: 'post-detail',
        params: { id: row.postId },
        query: { reply: row.targetId },
      }
    }
    return { name: 'post-detail', params: { id: row.postId } }
  }

  function detailLinkTitle(row: ForumReportQueueItem) {
    return row.targetType === 'reply'
      ? '新标签打开并定位到被举报回复'
      : '新标签打开帖子全文'
  }

  function targetDetailHref(row: ForumReportQueueItem) {
    return router.resolve(targetRoute(row)).href
  }

  function clipText(s: string, max = 360) {
    const t = s.replace(/\s+/g, ' ').trim()
    return t.length <= max ? t : `${t.slice(0, max)}…`
  }

  async function loadContextPreview(row: ForumReportQueueItem) {
    const id = row.id
    const currentScope = captureScope()
    if (!currentScope()) return
    const requestId = listRequestId
    previewByReportId.value = { ...previewByReportId.value, [id]: { loading: true } }
    try {
      const postRes = await getForumPost(row.postId)
      if (requestId !== listRequestId || !currentScope()) return
      if (!postRes.success || !postRes.data) {
        previewByReportId.value = {
          ...previewByReportId.value,
          [id]: { loading: false, unavailable: postRes.message ?? '主题不可读或已从列表移除。' },
        }
        return
      }

      let replySnippet: string | undefined
      let replyState: string | undefined
      let targetAuthorSub = row.targetAuthorSub?.trim() || postRes.data.authorId
      let targetAuthorDisplayName =
        row.targetType === 'post'
          ? row.targetAuthorDisplayName?.trim() || postRes.data.authorDisplayName
          : row.targetAuthorDisplayName?.trim()
      if (row.targetType === 'reply') {
        const modReply = await getModForumReply(row.targetId)
        if (requestId !== listRequestId || !currentScope()) return
        if (modReply.success && modReply.data?.id === row.targetId && modReply.data.postId === row.postId) {
          replyState = modReply.data.state
          replySnippet = clipText(modReply.data.body, 420)
          targetAuthorSub = modReply.data.authorId
          targetAuthorDisplayName = modReply.data.authorDisplayName
        } else {
          replySnippet ??= '暂未取得回复正文快照，请点击「查看详情」在新标签中核对。'
        }
      }

      previewByReportId.value = {
        ...previewByReportId.value,
        [id]: {
          loading: false,
          title: postRes.data.title.trim(),
          postSnippet: clipText(postRes.data.body, 520),
          replySnippet,
          replyState,
          postDetail: postRes.data,
          targetAuthorSub,
          targetAuthorDisplayName,
        },
      }
    } catch {
      if (requestId !== listRequestId || !currentScope()) return
      previewByReportId.value = {
        ...previewByReportId.value,
        [id]: { loading: false, unavailable: '加载上下文失败，请稍后重试。' },
      }
    }
  }

  async function load() {
    const currentScope = captureScope()
    if (!currentScope()) return
    const requestId = ++listRequestId
    loading.value = true
    previewByReportId.value = {}
    confirmedByPostId.value.clear()
    try {
      const requestedPage = page.value
      const res = await listModerationForumReports(
        requestedPage,
        pageSize.value,
        statusFilter.value || undefined,
      )
      if (requestId !== listRequestId || !currentScope()) return
      if (!res.success || !res.data) {
        expandedReportId.value = null
        ElMessage.error(res.message ?? '加载失败')
        items.value = []
        totalCount.value = 0
        return
      }
      const data = res.data
      const size = data.pageSize > 0 ? data.pageSize : pageSize.value
      const current = data.page > 0 ? data.page : requestedPage
      const last = Math.max(1, Math.ceil(data.totalCount / size))
      const outOfRange = data.items.length === 0 && requestedPage > last
      // 回填服务端分页时不触发翻页查询。仅空页越界且仍有工单时补查更小的有效页。
      syncingPagination = true
      pageSize.value = size
      page.value = data.totalCount === 0 ? 1 : outOfRange ? last : current
      syncingPagination = false
      if (outOfRange && data.totalCount > 0) {
        expandedReportId.value = null
        return await load()
      }

      items.value = data.items
      totalCount.value = data.totalCount
      const expanded = items.value.find(row => row.id === expandedReportId.value)
      if (expanded) void loadContextPreview(expanded)
      else expandedReportId.value = null
    } finally {
      if (requestId === listRequestId) loading.value = false
    }
  }

  function onGovernanceDeletedFromQueue() {
    void load()
  }

  function toggleReportRow(row: ForumReportQueueItem) {
    if (expandedReportId.value === row.id) {
      expandedReportId.value = null
      return
    }
    expandedReportId.value = row.id
    const cur = previewByReportId.value[row.id]
    if (!cur || (!cur.loading && cur.unavailable)) void loadContextPreview(row)
  }

  function governancePostSnapshotList(row: ForumReportQueueItem): ForumPostDetail[] {
    const p = previewByReportId.value[row.id]
    if (!p || p.loading !== false || p.unavailable || !p.postDetail) return []
    const confirmed = confirmedByPostId.value.get(row.postId)
    return [confirmed ? { ...p.postDetail, ...confirmed } : p.postDetail]
  }

  function onFilterChange() {
    expandedReportId.value = null
    if (page.value === 1) void load()
    else page.value = 1
  }

  function statusSuccessLabel(s: ForumReportModStatus): string {
    if (s === 'pending') return '已设为待处理'
    if (s === 'rejected') return '已设为已驳回'
    return '已设为已处置'
  }

  async function saveDecision(row: ForumReportQueueItem, next?: ForumReportModStatus) {
    const currentScope = captureScope()
    if (!currentScope() || loading.value || busyIds.has(row.id)) return
    if (!row.updatedAtUtc?.trim()) {
      ElMessage.error('举报更新时间缺失，请刷新后重试')
      return
    }
    busyIds.add(row.id)
    try {
      const res = next
        ? await patchModerationForumReportStatus(row.id, next, row.updatedAtUtc)
        : await postModReportAcknowledge(row.id, row.updatedAtUtc)
      if (!currentScope()) return
      if (res.success) {
        ElMessage.success(next ? statusSuccessLabel(next) : '已标记受理')
      } else if (res.code === 'REPORT_CHANGED' || res.code === 'REPORT_NOT_PENDING' || res.code === 'NOT_FOUND') {
        ElMessage.error('举报状态已变更，正在刷新列表，请核对后再操作')
      } else {
        ElMessage.error(res.message ?? '操作失败')
        return
      }
      await load()
    } finally {
      if (currentScope()) busyIds.delete(row.id)
    }
  }

  function applyStatus(row: ForumReportQueueItem, next: ForumReportModStatus) {
    if (row.status !== next) return saveDecision(row, next)
  }

  function acknowledgeReport(row: ForumReportQueueItem) {
    if (row.status === 'pending' && !row.acknowledgedAtUtc) return saveDecision(row)
  }

  function isClosedReport(row: ForumReportQueueItem) {
    return row.status === 'resolved' || row.status === 'rejected'
  }

  function exportEvidenceErrorMessage(code?: string, fallback?: string) {
        if (code === 'REPORT_NOT_CLOSED') return '仅已结案举报可导出证据包'
        if (code === 'EVIDENCE_EXPIRED') return '证据已过期或不存在，无法导出'
        if (code === 'REPORT_NOT_FOUND') return '举报不存在，无法导出'
    return fallback ?? '导出失败'
  }

  async function exportReportEvidence(row: ForumReportQueueItem) {
    const currentScope = captureScope()
    if (!currentScope() || !isClosedReport(row) || exportBusyId.value) return
    exportBusyId.value = row.id
    try {
      const res = await downloadModReportEvidence(row.id)
      if (!currentScope()) return
      if (!res.success || !res.data) {
        ElMessage.error(exportEvidenceErrorMessage(res.code, res.message))
        return
      }
      const url = URL.createObjectURL(res.data)
      try {
        const anchor = document.createElement('a')
        anchor.href = url
        anchor.download = `report-${row.id}-evidence.zip`
        anchor.click()
        ElMessage.success('证据包已开始下载')
      } finally {
        URL.revokeObjectURL(url)
      }
    } finally {
      if (currentScope()) exportBusyId.value = null
    }
  }

  function statusRowLabel(row: ForumReportQueueItem) {
    if (row.status === 'pending' && row.acknowledgedAtUtc) return '已受理'
    if (row.status === 'pending') return '待处理'
    if (row.status === 'rejected') return '已驳回'
    if (row.status === 'resolved') return '已处置'
    return row.status
  }

  function reportPreviewIdle(rowId: string): ReportPreviewIdle | undefined {
    const p = previewByReportId.value[rowId]
    if (!p || p.loading !== false) return undefined
    return p
  }

  function targetAuthorSubForRow(row: ForumReportQueueItem): string | undefined {
    const fromRow = row.targetAuthorSub?.trim()
    if (fromRow) return fromRow
    const p = previewByReportId.value[row.id]
    if (p && p.loading === false) return p.targetAuthorSub
    return undefined
  }

  function targetAuthorDisplayNameForRow(row: ForumReportQueueItem): string | undefined {
    const fromRow = row.targetAuthorDisplayName?.trim()
    if (fromRow) return fromRow
    const p = previewByReportId.value[row.id]
    if (p && p.loading === false) return p.targetAuthorDisplayName
    return undefined
  }

  function targetTypeLabel(targetType: string) {
    return targetType === 'reply' ? '回复' : '主帖'
  }

  function targetAuthorLabelForRow(row: ForumReportQueueItem): string | undefined {
    const sub = targetAuthorSubForRow(row)
    if (!sub) return undefined
    return forumAuthorLabel(targetAuthorDisplayNameForRow(row), sub)
  }

  function targetSummaryForRow(row: ForumReportQueueItem): string {
    const kind = targetTypeLabel(row.targetType)
    const author = targetAuthorLabelForRow(row)
    return author ? `${kind} · ${author}` : kind
  }

  function openSanctionDialog(row: ForumReportQueueItem, type: 'warning' | 'mute') {
    sanctionTargetRow.value = row
    sanctionType.value = type
    sanctionDuration.value = '24h'
    sanctionReason.value = ''
    sanctionDialogOpen.value = true
  }

  function closeSanctionDialog() {
    sanctionDialogOpen.value = false
    sanctionTargetRow.value = null
  }

  const canSubmitSanction = computed(
    () => sanctionReason.value.trim().length > 0 && Boolean(sanctionTargetRow.value),
  )

  async function submitSanction() {
    const currentScope = captureScope()
    if (!currentScope()) return
    const row = sanctionTargetRow.value
    if (!row || !sanctionReason.value.trim()) return
    if (!targetAuthorSubForRow(row)) {
      ElMessage.error('无法解析被举报作者，内容可能已彻底删除')
      return
    }

    sanctionBusy.value = true
    try {
      const res = await postModReportSanction(row.id, {
        type: sanctionType.value,
        reason: sanctionReason.value.trim(),
        durationPreset: sanctionType.value === 'mute' ? sanctionDuration.value : undefined,
      })
      if (!currentScope()) return
      if (!res.success) {
        ElMessage.error(res.message ?? '操作失败')
        return
      }
      ElMessage.success(sanctionType.value === 'warning' ? '已发出警告' : '已禁言')
      closeSanctionDialog()
    } finally {
      if (currentScope()) sanctionBusy.value = false
    }
  }

  function reportContextForRow(row: ForumReportQueueItem) {
    const currentScope = captureScope()
    const { id: reportId, postId } = row
    return {
      reportId,
      replyState: reportPreviewIdle(reportId)?.replyState,
      onPostUpdated(patch: Partial<ForumPostDetail>) {
        if (!currentScope()) return
        const updates = confirmedByPostId.value
        updates.set(postId, { ...updates.get(postId), ...patch })
      },
    }
  }

  function reportPreviewIdleList(rowId: string): ReportPreviewIdle[] {
    const p = reportPreviewIdle(rowId)
    return p ? [p] : []
  }

  watch([page, pageSize], () => {
    if (syncingPagination) return
    expandedReportId.value = null
    void load()
  }, { flush: 'sync' })

  watch([() => auth.sessionVersion, canModerate, scope], () => {
    scopeVersion++
    exportBusyId.value = null
    sanctionBusy.value = false
    listRequestId++
    items.value = []
    totalCount.value = 0
    expandedReportId.value = null
    previewByReportId.value = {}
    confirmedByPostId.value.clear()
    busyIds.clear()
    sanctionDialogOpen.value = false
    sanctionTargetRow.value = null
    sanctionReason.value = ''
    void load()
  })

  onScopeDispose(() => {
    disposed = true
    listRequestId++
  })

  onMounted(() => {
    void load()
  })

  return {
    router,
    canModerate,
    loading,
    items,
    totalCount,
    page,
    pageSize,
    statusFilter,
    busyIds,
    exportBusyId,
    expandedReportId,
    previewByReportId,
    statusOptions,
    formatUtc,
    targetDetailHref,
    detailLinkTitle,
    toggleReportRow,
    governancePostSnapshotList,
    onGovernanceDeletedFromQueue,
    onFilterChange,
    applyStatus,
    acknowledgeReport,
    exportReportEvidence,
    isClosedReport,
    statusRowLabel,
    reportPreviewIdleList,
    reportContextForRow,
    targetAuthorSubForRow,
    targetAuthorLabelForRow,
    targetSummaryForRow,
    targetTypeLabel,
    sanctionDialogOpen,
    sanctionType,
    sanctionDuration,
    sanctionReason,
    sanctionBusy,
    durationOptions,
    canSubmitSanction,
    openSanctionDialog,
    closeSanctionDialog,
    submitSanction,
  }
}
