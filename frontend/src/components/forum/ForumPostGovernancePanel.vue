<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import type { ForumPostDetail } from '@/api/clients'
import {
  ALL_MODERATION_AUDIT_ACTIONS,
  MODERATION_AUDIT_ACTION_FILTER_OPTIONS,
  moderationAuditActionQueryValue,
  type ModerationAuditActionFilterValue,
} from '@/constants/moderationAuditActions'
import { useAuthStore } from '@/stores/auth'
import { useCurrentUser } from '@/composables/useCurrentUser'
import { usePostGovernance } from '@/composables/usePostGovernance'
import { confirmDeleteAuthorForumPost, confirmDeleteModerationForumPost, confirmDeleteModerationForumReply } from '@/utils/moderationForumConfirm'

const props = withDefaults(
  defineProps<{
    postId: string
    /** 父组件已持有帖子时传入，可避免重复请求；举报队列不传则由本组件自行拉取。 */
    postSnapshot?: ForumPostDetail | null
    variant?: 'default' | 'compact'
    /** 举报对象为回复时快捷删除该回复。 */
    focusReplyId?: string
    /** 举报对象为回复时在队列中仅展示删除该回复（隐藏置顶、锁帖、删帖、操作记录）。 */
    replyDeleteOnly?: boolean
    /** 举报队列上下文：删内容时传 reportId 写入审计，不向作者通知或披露原因。 */
    reportContext?: { reportId: string; replyState?: string; onPostUpdated: (patch: Partial<ForumPostDetail>) => void }
  }>(),
  { postSnapshot: undefined, variant: 'default', replyDeleteOnly: false, reportContext: undefined },
)

const emit = defineEmits<{
  /** 帖子字段在治理后发生变化（置顶、锁回、删回复影响评论数等）。 */
  postUpdated: [patch: Partial<ForumPostDetail>]
  postDeleted: []
  replyDeleted: [replyId: string]
}>()

const router = useRouter()
const auth = useAuthStore()
const { canModerate: canModerateUser, userId } = useCurrentUser()
const canModerate = computed(() => canModerateUser.value)
const governance = usePostGovernance()

const resolving = ref(false)
const resolveError = ref<string | null>(null)
const localPost = ref<ForumPostDetail | null>(null)

const stickyBusy = ref(false)
const featuredBusy = ref(false)
const lockBusy = ref(false)
const deletePostBusy = ref(false)
const deleteFocusReplyBusy = ref(false)

const auditOpen = ref(false)
const auditLoading = ref(false)
const auditError = ref<string | null>(null)
const auditItems = ref<
  Array<{ id: string; actionLabel: string; operatorDisplayName: string; occurredAtUtc: string }>
>([])
const auditPage = ref(1)
const auditPageSize = ref(10)
const auditTotal = ref(0)
const auditActionFilter = ref<ModerationAuditActionFilterValue>(ALL_MODERATION_AUDIT_ACTIONS)
const auditTimeRange = ref<[Date, Date] | null>(null)

const auditActionOptions = MODERATION_AUDIT_ACTION_FILTER_OPTIONS

const rootClasses = computed(() => ({
  'forum-governance-panel': true,
  'forum-governance-panel--compact': props.variant === 'compact',
}))

const showReplyDeleteOnly = computed(
  () => props.replyDeleteOnly === true && Boolean(props.focusReplyId?.trim()),
)

function applySnapshot(p: ForumPostDetail) {
  localPost.value = { ...p }
}

let postRequestId = 0

async function resolveLocalPost() {
  const requestId = ++postRequestId
  if (!props.postId.trim()) {
    resolveError.value = '帖子不存在'
    localPost.value = null
    resolving.value = false
    return
  }

  resolveError.value = null

  if (props.postSnapshot?.id === props.postId) {
    resolving.value = false
    applySnapshot(props.postSnapshot)
    return
  }

  resolving.value = true
  localPost.value = null
  try {
    const res = await governance.fetchPost(props.postId)
    if (requestId !== postRequestId) return
    if (!res.success || !res.data) {
      resolveError.value = res.message ?? '主题不可读或已删除'
      localPost.value = null
      return
    }

    applySnapshot(res.data)
  } catch {
    if (requestId !== postRequestId) return
    resolveError.value = '加载失败，请稍后重试'
    localPost.value = null
  } finally {
    if (requestId === postRequestId) resolving.value = false
  }
}

watch(
  () => [props.postId, props.postSnapshot, userId.value] as const,
  () => void resolveLocalPost(),
  { deep: true, immediate: true },
)

function formatUtc(iso: string) {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleString('zh-CN')
}

function toUtcIso(d: Date) {
  return d.toISOString()
}

let auditRequestId = 0

// 只比较当前值会漏掉离开后重新访问同一帖或同一账号的情况。
let visit = 0
watch(
  [userId, canModerate, () => props.postId, () => props.focusReplyId, () => props.reportContext?.reportId],
  () => {
    visit++
    auditOpen.value = false
    stickyBusy.value = featuredBusy.value = lockBusy.value = false
    deletePostBusy.value = deleteFocusReplyBusy.value = false
  },
  { flush: 'sync' },
)
onBeforeUnmount(() => {
  visit++
  postRequestId++
  auditRequestId++
})

watch(auditOpen, (open) => {
  if (!open) {
    auditRequestId++
    auditLoading.value = false
  }
})

async function loadAudit() {
  const requestId = ++auditRequestId
  auditLoading.value = true
  auditError.value = null
  auditItems.value = []
  try {
    const res = await governance.fetchAuditByPost(props.postId, {
      page: auditPage.value,
      pageSize: auditPageSize.value,
      action: moderationAuditActionQueryValue(auditActionFilter.value),
      fromUtc: auditTimeRange.value?.[0] ? toUtcIso(auditTimeRange.value[0]) : undefined,
      toUtc: auditTimeRange.value?.[1] ? toUtcIso(auditTimeRange.value[1]) : undefined,
    })
    if (requestId !== auditRequestId) return
    if (!res.success || !res.data) {
      auditError.value = res.message ?? '加载失败'
      auditTotal.value = 0
      return
    }
    auditTotal.value = res.data.totalCount
    auditItems.value = res.data.items.map((x) => ({
      id: x.id,
      actionLabel: x.actionLabel?.trim() || '操作',
      operatorDisplayName: x.operatorDisplayName?.trim() || '用户',
      occurredAtUtc: x.occurredAtUtc,
    }))
  } catch (e) {
    if (requestId !== auditRequestId) return
    auditError.value = e instanceof Error ? e.message : '网络异常，请稍后重试'
    auditTotal.value = 0
  } finally {
    if (requestId === auditRequestId) auditLoading.value = false
  }
}

function onAuditFilterChange() {
  auditPage.value = 1
  if (auditOpen.value) void loadAudit()
}

function onAuditPageChange(page: number) {
  auditPage.value = page
  void loadAudit()
}

function openAudit() {
  auditActionFilter.value = ALL_MODERATION_AUDIT_ACTIONS
  auditTimeRange.value = null
  auditPage.value = 1
  auditOpen.value = true
  void loadAudit()
}

/** 帖子详情列表内删回复后，若抽屉已打开则刷新列表。 */
function refreshAuditIfOpen() {
  if (auditOpen.value) void loadAudit()
}

const flags = {
  isSticky: { busy: stickyBusy, send: governance.toggleSticky, on: '已置顶', off: '已取消置顶' },
  isFeatured: { busy: featuredBusy, send: governance.toggleFeatured, on: '已加精', off: '已取消精华' },
  repliesLocked: { busy: lockBusy, send: governance.toggleRepliesLocked, on: '已禁止回复', off: '已允许回复' },
}

async function toggle(field: keyof typeof flags, value: boolean) {
  if (!canModerate.value || !localPost.value) return
  const current = visit
  const actor = userId.value
  const report = props.reportContext
  const flag = flags[field]
  flag.busy.value = true
  try {
    const res = await flag.send(props.postId, value)
    const patch = { [field]: value }
    // 工单折叠会卸载面板，已确认的变更仍须回写发起操作的工单。
    if (res.success && actor === userId.value) report?.onPostUpdated(patch)
    if (current !== visit) return
    if (!res.success) {
      ElMessage.error(res.message ?? '操作失败')
      return
    }
    if (localPost.value) localPost.value = { ...localPost.value, ...patch }
    if (!report) emit('postUpdated', patch)
    refreshAuditIfOpen()
    ElMessage.success(value ? flag.on : flag.off)
  } finally {
    if (current === visit) flag.busy.value = false
  }
}

async function onDeletePost() {
  if (!canModerate.value || !localPost.value) return
  const current = visit
  const version = auth.sessionVersion
  const isAuthor = Boolean(userId.value && userId.value === localPost.value.authorId)
  const ok = isAuthor
    ? await confirmDeleteAuthorForumPost()
    : await confirmDeleteModerationForumPost()
  if (!ok || current !== visit || !auth.isCurrentSession(version) || !localPost.value) return

  let reportPayload: { reportId: string } | undefined
  if (props.reportContext?.reportId) {
    reportPayload = { reportId: props.reportContext.reportId }
  }

  deletePostBusy.value = true
  try {
    const res = await governance.deletePost(props.postId, isAuthor, reportPayload)
    if (current !== visit || !auth.isCurrentSession(version)) return
    if (!res.success) {
      ElMessage.error(res.message ?? '删除失败')
      return
    }
    ElMessage.success('帖子已删除')
    emit('postDeleted')
    if (!props.reportContext) await router.push('/')
  } finally {
    if (current === visit) deletePostBusy.value = false
  }
}

async function onDeleteFocusedReply() {
  if (!canModerate.value || !props.focusReplyId?.trim() || !localPost.value) return
  const current = visit
  const version = auth.sessionVersion
  const rid = props.focusReplyId.trim()
  const ok = await confirmDeleteModerationForumReply()
  if (!ok || current !== visit || !auth.isCurrentSession(version) || !localPost.value) return

  let reportPayload: { reportId: string; reason?: string } | undefined
  if (props.reportContext?.reportId) {
    reportPayload = { reportId: props.reportContext.reportId }
  }

  deleteFocusReplyBusy.value = true
  try {
    const res = await governance.deleteReply(props.postId, rid, reportPayload)
    if (current !== visit || !auth.isCurrentSession(version) || !localPost.value) return
    if (!res.success) {
      ElMessage.error(res.message ?? '删除失败')
      return
    }

    ElMessage.success('回复已删除')
    // 待审回复没有计入公开数。缺少快照时由工单刷新读回服务端计数。
    if (props.reportContext?.replyState === 'published') {
      const nextComments = Math.max(0, localPost.value.comments - 1)
      localPost.value = { ...localPost.value, comments: nextComments }
      emit('postUpdated', { comments: nextComments })
    }
    emit('replyDeleted', rid)
    refreshAuditIfOpen()
  } finally {
    if (current === visit) deleteFocusReplyBusy.value = false
  }
}

defineExpose({ refreshAuditIfOpen })
</script>

<template>
  <div v-if="canModerate" :class="rootClasses">
    <template v-if="resolving">
      <el-skeleton :rows="2" animated />
    </template>

    <div v-else-if="resolveError" class="forum-governance-panel__warn">{{ resolveError }}</div>

    <template v-else-if="localPost">
      <template v-if="showReplyDeleteOnly">
        <div class="forum-governance-panel__layout forum-governance-panel__layout--actions-only">
          <div class="forum-governance-panel__actions">
            <el-button
              type="danger"
              plain
              size="small"
              :loading="deleteFocusReplyBusy"
              @click="onDeleteFocusedReply"
            >
              删除该回复
            </el-button>
          </div>
        </div>
      </template>
      <template v-else>
        <div class="forum-governance-panel__layout forum-governance-panel__layout--actions-only">
          <div class="forum-governance-panel__actions">
            <el-button
              v-if="!localPost.isSticky"
              type="primary"
              size="small"
              :loading="stickyBusy"
              @click="toggle('isSticky', true)"
            >
              置顶
            </el-button>
            <el-button v-else type="primary" plain size="small" :loading="stickyBusy" @click="toggle('isSticky', false)">
              取消置顶
            </el-button>
            <el-button
              v-if="!localPost.isFeatured"
              type="warning"
              plain
              size="small"
              :loading="featuredBusy"
              @click="toggle('isFeatured', true)"
            >
              加精
            </el-button>
            <el-button v-else type="warning" plain size="small" :loading="featuredBusy" @click="toggle('isFeatured', false)">
              取消精华
            </el-button>
            <el-button
              v-if="!localPost.repliesLocked"
              type="primary"
              plain
              size="small"
              :loading="lockBusy"
              @click="toggle('repliesLocked', true)"
            >
              锁帖禁回
            </el-button>
            <el-button v-else type="primary" plain size="small" :loading="lockBusy" @click="toggle('repliesLocked', false)">
              解除禁回
            </el-button>
            <el-button type="danger" plain size="small" :loading="deletePostBusy" @click="onDeletePost">
              删帖
            </el-button>
            <el-button type="info" plain size="small" @click="openAudit">操作记录</el-button>
          </div>
        </div>

        <div v-if="focusReplyId?.trim()" class="forum-governance-panel__focus">
          <span class="forum-governance-panel__focus-label">被举报回复</span>
          <el-button
            type="danger"
            plain
            size="small"
            :loading="deleteFocusReplyBusy"
            @click="onDeleteFocusedReply"
          >
            删除该回复
          </el-button>
        </div>
      </template>
    </template>

    <el-drawer v-if="!showReplyDeleteOnly" v-model="auditOpen" title="操作记录" size="420px" destroy-on-close>
      <div class="audit-toolbar">
        <el-select
          v-model="auditActionFilter"
          class="audit-toolbar__select"
          @change="onAuditFilterChange"
        >
          <el-option
            v-for="opt in auditActionOptions"
            :key="opt.value"
            :label="opt.label"
            :value="opt.value"
          />
        </el-select>
        <el-date-picker
          v-model="auditTimeRange"
          class="audit-toolbar__range"
          type="datetimerange"
          range-separator="至"
          start-placeholder="开始时间"
          end-placeholder="结束时间"
          @change="onAuditFilterChange"
        />
      </div>

      <el-skeleton v-if="auditLoading" :rows="6" animated />
      <div v-else-if="auditError" class="audit-state audit-state--error">
        <p>{{ auditError }}</p>
        <el-button type="primary" plain size="small" @click="loadAudit">重试</el-button>
      </div>
      <div v-else-if="!auditItems.length" class="audit-state">暂无匹配记录</div>
      <div v-else class="audit-list">
        <div v-for="item in auditItems" :key="item.id" class="audit-row">
          <div class="audit-row__top">
            <el-tag size="small" effect="plain">{{ item.actionLabel }}</el-tag>
            <span class="audit-time">{{ formatUtc(item.occurredAtUtc) }}</span>
          </div>
          <div class="audit-operator">操作者：{{ item.operatorDisplayName }}</div>
        </div>
      </div>

      <div v-if="!auditLoading && auditTotal > auditPageSize" class="audit-pagination">
        <el-pagination
          layout="prev, pager, next"
          :current-page="auditPage"
          :page-size="auditPageSize"
          :total="auditTotal"
          @current-change="onAuditPageChange"
        />
      </div>
    </el-drawer>
  </div>
</template>

<style scoped>
.forum-governance-panel {
  margin-top: var(--space-lg);
  padding-top: var(--space-md);
  border-top: 1px solid var(--border-color);
}

.forum-governance-panel--compact {
  margin-top: var(--space-sm);
  padding-top: var(--space-sm);
}

.forum-governance-panel--compact .forum-governance-panel__layout {
  flex-direction: column;
  align-items: stretch;
}

.forum-governance-panel__warn {
  color: var(--text-secondary);
  font-size: var(--font-sm);
  line-height: var(--line-height);
}

.forum-governance-panel__layout {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-md);
  flex-wrap: wrap;
}

.forum-governance-panel__layout--actions-only {
  justify-content: flex-start;
}

.forum-governance-panel__actions {
  display: flex;
  align-items: center;
  gap: var(--space-12);
  flex-wrap: wrap;
}

.forum-governance-panel__focus {
  margin-top: var(--space-sm);
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-md);
  flex-wrap: wrap;
  padding: var(--space-sm) var(--space-md);
  border-radius: var(--radius-md);
  background: var(--bg-muted, rgba(0, 0, 0, 0.04));
  border: 1px solid var(--border-color-subtle, var(--border-color));
}

.forum-governance-panel__focus-label {
  font-size: var(--font-xs);
  color: var(--text-secondary);
}

.audit-state {
  color: var(--text-secondary);
  font-size: var(--font-sm);
  line-height: var(--line-height);
  padding: var(--space-md) 0;
}

.audit-state--error {
  color: var(--text-secondary);
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: var(--space-sm);
}

.audit-state--error p {
  margin: 0;
}

.audit-toolbar {
  display: flex;
  flex-direction: column;
  gap: var(--space-sm);
  margin-bottom: var(--space-md);
}

.audit-toolbar__select,
.audit-toolbar__range {
  width: 100%;
}

.audit-pagination {
  margin-top: var(--space-md);
  display: flex;
  justify-content: center;
}

.audit-list {
  display: flex;
  flex-direction: column;
  gap: var(--space-md);
}

.audit-row {
  padding: var(--space-md);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-lg);
  background: var(--bg-card);
}

.audit-row__top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-12);
}

.audit-time {
  color: var(--text-secondary);
  font-size: var(--font-xs);
}

.audit-operator {
  margin-top: var(--space-sm);
  color: var(--text-secondary);
  font-size: var(--font-xs);
  line-height: var(--line-height);
}
</style>
