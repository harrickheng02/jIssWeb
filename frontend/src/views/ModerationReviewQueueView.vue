<script setup lang="ts">
import { onBeforeUnmount, ref, shallowReactive, watch } from 'vue'
import { useAuthStore } from '@/stores/auth'
import { ElMessage, ElMessageBox } from 'element-plus'
import { CaretBottom, CaretRight } from '@element-plus/icons-vue'
import type { ReviewQueueItemDto } from '@/api/clients'
import {
  approveModerationReviewItem,
  listModerationReviewQueue,
  rejectModerationReviewItem,
} from '@/api/clients'

type Decision = NonNullable<ReviewQueueItemDto['pendingDecision']>
const auth = useAuthStore()
const loading = ref(false)
const busy = shallowReactive(new Map<string, { action: Decision; confirming: boolean }>())
let requestId = 0
// 只有用户切换查询才使已提交操作的回包失效，同页其他行提交后的刷新不影响它。
let queryVersion = 0
const errorText = ref('')
const items = ref<ReviewQueueItemDto[]>([])
const totalCount = ref(0)
const page = ref(1)
const pageSize = ref(20)
const statusFilter = ref('pending')
const expandedId = ref('')

const statusOptions = [
  { value: 'pending', label: '待裁决' },
  { value: 'flagged', label: '已标记' },
  { value: '', label: '全部' },
]

const verdictLabels: Record<string, string> = {
  spam: '广告推广',
  sexual: '色情低俗',
  political: '政治敏感',
  other: '其他违规',
}

const sourceLabels: Record<string, string> = {
  llm: '模型判定',
  duplicate: '重复内容',
}

const statusLabels: Record<string, string> = {
  pending: '待裁决',
  flagged: '已标记',
  approved: '已通过',
  rejected: '已驳回',
}

const decisionLabels = { approve: '通过', reject: '驳回' }

function verdictLabel(row: ReviewQueueItemDto) {
  if (!row.verdict) return '—'
  return verdictLabels[row.verdict] ?? row.verdict
}

function confidenceText(row: ReviewQueueItemDto) {
  return typeof row.confidence === 'number' ? `${Math.round(row.confidence * 100)}%` : '—'
}

function formatUtc(value?: string | null) {
  if (!value) return '—'
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleString()
}

function toggleRow(row: ReviewQueueItemDto) {
  if (items.value.includes(row)) expandedId.value = expandedId.value === row.id ? '' : row.id
}

function clearList() {
  items.value = []
  totalCount.value = 0
  expandedId.value = ''
  errorText.value = ''
  // 确认只对当前行有效。已发出的操作则保留互斥，防止刷新后重复提交。
  for (const [id, task] of busy) {
    if (task.confirming) busy.delete(id)
  }
}

async function load() {
  const id = ++requestId
  const version = auth.sessionVersion
  const current = () => id === requestId && auth.isCurrentSession(version)
  clearList()
  loading.value = auth.canModerate && current()
  if (!loading.value) return
  try {
    // 末页最后一条被处置时只补查一次，以服务端实际每页条数为准。
    for (let attempt = 0; attempt < 2; attempt++) {
      const requested = page.value
      const res = await listModerationReviewQueue(requested, pageSize.value, statusFilter.value)
      if (!current()) return
      if (!res.success || !res.data) {
        errorText.value = res.message ?? '加载失败'
        return
      }
      const data = res.data
      if (data.pageSize > 0) pageSize.value = data.pageSize
      const last = Math.max(1, Math.ceil(data.totalCount / pageSize.value))
      const pastEnd = !data.items.length && requested > last
      page.value = data.totalCount === 0 ? 1 : pastEnd ? last : data.page || requested
      if (pastEnd && data.totalCount > 0) {
        if (attempt === 0) continue
        errorText.value = '队列已更新，请刷新查看当前页'
        return
      }
      items.value = data.items
      totalCount.value = data.totalCount
      return
    }
  } catch (e) {
    if (current()) errorText.value = e instanceof Error ? e.message : '网络异常，请刷新重试'
  } finally {
    if (current()) loading.value = false
  }
}

function onFilterChange() {
  queryVersion++
  page.value = 1
  void load()
}

function onPageChange(next: number) {
  if (page.value === next) return
  queryVersion++
  page.value = next
  void load()
}

function canDecide(row: ReviewQueueItemDto, action: Decision) {
  return !busy.has(row.id) && (row.status === 'pending' || row.status === 'flagged')
    && (!row.pendingDecision || row.pendingDecision === action)
}

async function decide(row: ReviewQueueItemDto, action: Decision) {
  const version = auth.sessionVersion
  if (!auth.canModerate || !auth.isCurrentSession(version)) return
  if (!items.value.includes(row) || !canDecide(row, action)) return
  const query = queryVersion
  const task = { action, confirming: action === 'reject' }
  busy.set(row.id, task)
  const current = () => query === queryVersion && busy.get(row.id) === task && auth.isCurrentSession(version)
  try {
    if (task.confirming) {
      try {
        await ElMessageBox.confirm('驳回将删除该内容并写入审计记录。确认驳回？', '驳回待审内容', {
          type: 'warning',
          confirmButtonText: '驳回并删除',
          cancelButtonText: '取消',
        })
      } catch {
        return
      }
      if (!current()) return
      task.confirming = false
    }
    const send = action === 'approve' ? approveModerationReviewItem : rejectModerationReviewItem
    const res = await send(row.id)
    if (!current()) return
    if (res.success) {
      ElMessage.success(action === 'approve' ? '已通过，内容公开可见' : '已驳回并删除')
    } else if (res.code === 'ALREADY_HANDLED') {
      ElMessage.warning(res.message ?? '该项已处置')
    } else if (res.code === 'TARGET_BUSY') {
      ElMessage.warning(res.message ?? '该内容还有其他裁决正在处理')
    } else if (res.code === 'TARGET_UNAVAILABLE') {
      ElMessage.error(res.message ?? '目标内容不可处置')
    } else {
      ElMessage.error(res.message ?? '操作失败，请稍后重试')
      return
    }
    void load()
  } catch (e) {
    if (current()) ElMessage.error(e instanceof Error ? e.message : '网络异常，请稍后重试')
  } finally {
    if (busy.get(row.id) === task) busy.delete(row.id)
  }
}

function invalidate() {
  requestId++
  busy.clear()
  clearList()
  loading.value = false
  page.value = 1
}

onBeforeUnmount(invalidate)
watch([() => auth.sessionVersion, () => auth.canModerate], invalidate, { flush: 'sync' })
watch([() => auth.sessionVersion, () => auth.canModerate], load, { immediate: true })
</script>

<template>
  <section class="review-queue">
    <div class="review-queue__head">
      <p class="review-queue__lead">
        <strong>内容复审</strong>由 AI 预筛。待裁决内容仅作者与版主可见，已标记内容通常仍公开。
        <strong>通过</strong>后内容公开，<strong>驳回</strong>会删除内容。两种裁决都会写入审计记录。
      </p>
      <div class="review-queue__controls">
        <el-select
          v-model="statusFilter"
          aria-label="复审状态"
          class="review-queue__filter"
          placeholder="状态"
          :empty-values="[null, undefined]"
          @change="onFilterChange"
        >
          <el-option v-for="opt in statusOptions" :key="opt.value || 'all'" :label="opt.label" :value="opt.value" />
        </el-select>
        <el-button @click="load">刷新</el-button>
      </div>
    </div>

    <div v-if="errorText" role="alert" class="review-queue__error">{{ errorText }}</div>

    <el-skeleton v-else-if="loading" :rows="6" animated />

    <div v-else-if="!items.length" class="review-queue__empty">暂无待复审内容</div>

    <div v-else class="review-queue__list">
      <div v-for="row in items" :key="row.id" class="review-queue__row">
        <div class="review-queue__summary">
          <button
            type="button"
            class="review-queue__toggle"
            :aria-expanded="expandedId === row.id"
            @click="toggleRow(row)"
          >
            <el-icon class="review-queue__caret" aria-hidden="true">
              <CaretBottom v-if="expandedId === row.id" />
              <CaretRight v-else />
            </el-icon>

            <span class="review-queue__tags">
              <el-tag size="small" effect="plain">{{ row.boardId || '未知版区' }}</el-tag>
              <el-tag
                size="small"
                effect="plain"
                :type="row.status === 'pending' ? 'warning' : row.status === 'flagged' ? 'info' : 'success'"
              >
                {{ statusLabels[row.status] ?? row.status }}
              </el-tag>
              <el-tag size="small" effect="plain" type="danger">{{ verdictLabel(row) }}</el-tag>
              <span class="review-queue__meta">{{ confidenceText(row) }}</span>
              <span class="review-queue__meta">{{ sourceLabels[row.source] ?? row.source }}</span>
            </span>

            <span class="review-queue__title">{{ row.title || row.contentExcerpt || row.targetId }}</span>
          </button>
          <div class="review-queue__actions" role="group" :aria-label="row.title || row.contentExcerpt || row.targetId">
            <el-button
              size="small"
              type="primary"
              :loading="busy.get(row.id)?.action === 'approve'"
              :disabled="!canDecide(row, 'approve')"
              @click="decide(row, 'approve')"
            >
              {{ row.pendingDecision === 'approve' ? '重试通过' : '通过' }}
            </el-button>
            <el-button
              size="small"
              type="danger"
              plain
              :loading="busy.get(row.id)?.action === 'reject'"
              :disabled="!canDecide(row, 'reject')"
              @click="decide(row, 'reject')"
            >
              {{ row.pendingDecision === 'reject' ? '重试驳回' : '驳回' }}
            </el-button>
          </div>
        </div>

        <p v-if="row.pendingDecision" class="review-queue__retry">
          原裁决为{{ decisionLabels[row.pendingDecision] }}，尚未完成。可刷新查看进度，
          <template v-if="row.retryAfterUtc">或在 <time :datetime="row.retryAfterUtc">{{ formatUtc(row.retryAfterUtc) }}</time> 后</template>
          <template v-else>或</template>重试原裁决。
        </p>

        <div v-if="expandedId === row.id" class="review-queue__detail">
          <p class="review-queue__excerpt">{{ row.contentExcerpt || '（内容已删除）' }}</p>
          <dl class="review-queue__facts">
            <div>
              <dt>判定理由</dt>
              <dd>{{ row.reason || '—' }}</dd>
            </div>
            <div>
              <dt>内容状态</dt>
              <dd>{{ row.contentState || '—' }}</dd>
            </div>
            <div>
              <dt>作者</dt>
              <dd>{{ row.authorSubId || '—' }}</dd>
            </div>
            <div>
              <dt>入队时间</dt>
              <dd>{{ formatUtc(row.createdAtUtc) }}</dd>
            </div>
          </dl>
        </div>
      </div>
    </div>

    <div v-if="totalCount > pageSize" class="review-queue__pager">
      <el-pagination
        layout="prev, pager, next"
        :pager-count="5"
        :current-page="page"
        :page-size="pageSize"
        :total="totalCount"
        @current-change="onPageChange"
      />
    </div>
  </section>
</template>

<style scoped>
.review-queue {
  display: flex;
  flex-direction: column;
  gap: var(--space-16);
}

.review-queue__head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-16);
  padding: var(--space-16);
  background: var(--bg-card);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-lg);
  box-sizing: border-box;
}

.review-queue__lead {
  margin: 0;
  font-size: var(--font-sm);
  line-height: var(--line-height);
  color: var(--text-secondary);
}

.review-queue__controls {
  display: flex;
  gap: var(--space-8);
}

.review-queue__filter {
  width: 160px;
  flex: 0 0 auto;
}

.review-queue__error {
  padding: var(--space-12) var(--space-16);
  border-radius: var(--radius-md);
  background: var(--el-color-danger-light-9);
  color: var(--el-color-danger);
  font-size: var(--font-sm);
}

.review-queue__empty {
  padding: var(--space-32) var(--space-16);
  text-align: center;
  color: var(--text-secondary);
  font-size: var(--font-sm);
  background: var(--bg-card);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-lg);
}

.review-queue__list {
  display: flex;
  flex-direction: column;
  gap: var(--space-8);
}

.review-queue__row {
  padding: var(--space-12) var(--space-16);
  background: var(--bg-card);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-md);
  box-sizing: border-box;
  transition: border-color 0.15s ease;
}

.review-queue__row:hover {
  border-color: var(--color-primary);
}

.review-queue__toggle {
  flex: 1;
  min-width: 0;
  cursor: pointer;
  background: transparent;
  border: 0;
  padding: 0;
  font: inherit;
  text-align: start;
}

.review-queue__retry {
  color: var(--text-secondary);
  font-size: var(--font-sm);
  margin: var(--space-8) 0 0;
}

.review-queue__summary,
.review-queue__toggle {
  display: flex;
  align-items: center;
  gap: var(--space-12);
}

.review-queue__caret {
  color: var(--text-secondary);
  flex: 0 0 auto;
}

.review-queue__tags {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-8);
  min-width: 0;
}

.review-queue__meta {
  font-size: var(--font-xs);
  color: var(--text-secondary);
  white-space: nowrap;
}

.review-queue__title {
  flex: 1 1 auto;
  min-width: 0;
  font-size: var(--font-md);
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.review-queue__actions {
  display: flex;
  gap: var(--space-8);
  flex: 0 0 auto;
}

.review-queue__detail {
  margin-top: var(--space-12);
  padding-top: var(--space-12);
  border-top: 1px solid var(--border-color);
}

.review-queue__excerpt {
  margin: 0 0 var(--space-12);
  font-size: var(--font-sm);
  line-height: var(--line-height);
  color: var(--text-primary);
  word-break: break-word;
}

.review-queue__facts {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(160px, 1fr));
  gap: var(--space-8) var(--space-16);
  margin: 0;
}

.review-queue__facts dt {
  font-size: var(--font-xs);
  color: var(--text-secondary);
}

.review-queue__facts dd {
  margin: 0;
  font-size: var(--font-sm);
  color: var(--text-primary);
  word-break: break-word;
}

.review-queue__pager {
  display: flex;
  justify-content: safe flex-end;
  overflow-x: auto;
}

@media (max-width: 768px) {
  .review-queue__head {
    flex-direction: column;
  }

  .review-queue__controls {
    width: 100%;
  }

  .review-queue__filter {
    flex: 1;
    min-width: 0;
  }

  .review-queue__summary {
    flex-direction: column;
    align-items: stretch;
  }

  .review-queue__toggle {
    flex-wrap: wrap;
  }

  .review-queue__tags {
    flex: 1;
  }

  .review-queue__tags :deep(.el-tag) {
    max-width: 100%;
    height: auto;
    min-height: 20px;
    white-space: normal;
    overflow-wrap: anywhere;
  }

  .review-queue__actions :deep(button) {
    min-height: 36px;
  }

  .review-queue__title {
    flex-basis: 100%;
    white-space: normal;
    overflow-wrap: anywhere;
  }
}
</style>
