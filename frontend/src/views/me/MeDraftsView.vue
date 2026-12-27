<script setup lang="ts">
import { computed, reactive, ref, shallowRef, onMounted, onScopeDispose, watch } from 'vue'
import { useAuthStore } from '@/stores/auth'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import type { ForumPostListItem } from '@/api/clients'
import { useForumBoards } from '@/composables/useForumBoards'
import { useForumComposeForm } from '@/composables/useForumComposeForm'
import { useMeDrafts } from '@/composables/useMeDrafts'

const { forumBoards, loadForumBoards } = useForumBoards()
const boardsLoading = ref(false)
const originalBoard = ref('')
async function loadBoards() {
  if (boardsLoading.value) return
  boardsLoading.value = true
  try {
    await loadForumBoards()
  } finally {
    boardsLoading.value = false
  }
}
const router = useRouter()
const auth = useAuthStore()

let active = true
onScopeDispose(() => { active = false })
const current = (version: number) => active && auth.isCurrentSession(version)
type DraftAction = '发布' | '删除'
const changes = reactive(new Map<string, DraftAction>())
const editing = shallowRef<{ id: string } | null>(null)

watch(() => auth.sessionVersion, () => {
  originalBoard.value = ''
  changes.clear()
  editing.value = null
}, { flush: 'sync' })

const {
  page,
  loading,
  error,
  items,
  totalCount,
  totalPages,
  fetchDrafts,
  fetchDraftDetail,
  removeDraft,
  submitPublish,
} = useMeDrafts()

const {
  composeOpen,
  editTargetId,
  composeTitle,
  composeBody,
  composeBoardId,
  composeTags,
  composeSubmitting,
  composeSavingDraft,
  tagSuggestions,
  tagSuggestionsLoading,
  onTagSearch,
  onComposeTagsChange,
  openComposeDialogForDraftEdit,
  submitCompose,
  saveDraft,
} = useForumComposeForm({
  getDefaultBoardId: () => '',
  onDraftSaved() {
    void fetchDrafts()
  },
})

const editorBusy = computed(() => composeSubmitting.value || composeSavingDraft.value)
const boardReady = computed(() => forumBoards.value.some(board => board.id === composeBoardId.value))

// 板块接口可能晚于草稿详情返回。保留原板块，不能将旧草稿默认为首项。
function draftBoardId() {
  return forumBoards.value.find(board => board.title === originalBoard.value)?.id ?? ''
}
watch(forumBoards, () => {
  if (composeOpen.value && !composeBoardId.value) composeBoardId.value = draftBoardId()
})

function changing(id: string) {
  return changes.has(id) || (editorBusy.value && editTargetId.value === id)
}

function formatRelativeTime(iso: string) {
  const d = new Date(iso)
  const diff = Date.now() - d.getTime()
  const m = Math.floor(diff / 60000)
  if (m < 1) return '刚刚'
  if (m < 60) return `${m} 分钟前`
  const h = Math.floor(m / 60)
  if (h < 24) return `${h} 小时前`
  const days = Math.floor(h / 24)
  if (days < 7) return `${days} 天前`
  return d.toLocaleDateString('zh-CN')
}

async function editDraft(draft: ForumPostListItem) {
  const version = auth.sessionVersion
  if (!current(version) || !items.value.includes(draft)) return
  if (editorBusy.value || changes.has(draft.id) || editing.value?.id === draft.id) return
  const request = { id: draft.id }
  editing.value = request
  const res = await fetchDraftDetail(draft.id)
  if (editing.value !== request || !current(version)) return
  editing.value = null
  if (!items.value.some(item => item.id === draft.id)) return
  if (!res.success) {
    ElMessage.error(res.message)
    return
  }
  const full = res.data
  originalBoard.value = full.board
  openComposeDialogForDraftEdit({
    id: full.id,
    title: full.title,
    body: full.body,
    tags: full.tags,
    boardId: draftBoardId(),
  })
}

async function changeDraft(draft: ForumPostListItem, action: DraftAction) {
  const version = auth.sessionVersion
  if (changing(draft.id) || !current(version) || !items.value.includes(draft)) return
  const publish = action === '发布'
  if (publish && !draft.title?.trim()) {
    ElMessage.warning('请先填写标题再发布')
    void editDraft(draft)
    return
  }

  // 从确认到写入结束只锁定当前草稿，忽略该行尚未返回的详情。
  if (editing.value?.id === draft.id) editing.value = null
  changes.set(draft.id, action)
  try {
    const prompt = publish ? '将草稿直接发布为帖子？' : '确定要删除这篇草稿吗？此操作不可撤销。'
    try {
      await ElMessageBox.confirm(prompt, action + '草稿', {
        confirmButtonText: action,
        cancelButtonText: '取消',
        type: publish ? 'info' : 'warning',
      })
    } catch {
      return
    }
    if (!current(version) || !items.value.some(item => item.id === draft.id)) return
    const res = publish ? await submitPublish(draft.id) : await removeDraft(draft.id)
    if (!current(version)) return
    if (!res.success) {
      ElMessage.error(res.message ?? action + '失败')
      return
    }
    ElMessage.success('草稿已' + action)
    void fetchDrafts()
    if (publish && !composeOpen.value && !editing.value) {
      void router.push({ name: 'post-detail', params: { id: draft.id } })
    }
  } finally {
    if (current(version)) changes.delete(draft.id)
  }
}

function prevPage() {
  if (page.value > 1) {
    page.value -= 1
    void fetchDrafts()
  }
}

function nextPage() {
  if (page.value < totalPages.value) {
    page.value += 1
    void fetchDrafts()
  }
}

watch(() => auth.sessionVersion, () => {
  if (auth.sub) void fetchDrafts()
})

onMounted(() => {
  void loadBoards()
  void fetchDrafts()
})
</script>

<template>
  <div class="me-section">
    <h1 class="me-title">我的草稿</h1>

    <el-skeleton v-if="loading" :rows="4" animated />
    <div v-else-if="error" class="list-error">{{ error }}</div>
    <div v-else-if="!items.length" class="list-empty">暂无草稿</div>
    <div v-else class="draft-list">
      <el-card
        v-for="draft in items"
        :key="draft.id"
        shadow="never"
        class="draft-card"
      >
        <div class="draft-header">
          <div
            class="draft-title"
            role="link"
            tabindex="0"
            :aria-busy="editing?.id === draft.id"
            :aria-disabled="changes.has(draft.id)"
            @click="editDraft(draft)"
            @keydown.enter.prevent="editDraft(draft)"
          >
            {{ draft.title?.trim() || '（无标题）' }}
          </div>
          <el-tag size="small" type="info" effect="plain">草稿</el-tag>
        </div>
        <div v-if="draft.tags?.length" class="draft-tags">
          <el-tag v-for="tag in draft.tags" :key="tag" size="small">{{ tag }}</el-tag>
        </div>
        <div class="draft-meta">
          <span class="draft-time">创建于 {{ formatRelativeTime(draft.publishedAtUtc) }}</span>
          <span v-if="draft.updatedAtUtc" class="draft-time">已编辑 {{ formatRelativeTime(draft.updatedAtUtc) }}</span>
        </div>
        <div class="draft-actions">
          <el-button
            type="success"
            size="small"
            plain
            :loading="changes.get(draft.id) === '发布'"
            :disabled="changing(draft.id)"
            @click="changeDraft(draft, '发布')"
          >
            发布
          </el-button>
          <el-button
            type="danger"
            size="small"
            plain
            :loading="changes.get(draft.id) === '删除'"
            :disabled="changing(draft.id)"
            @click="changeDraft(draft, '删除')"
          >
            删除
          </el-button>
        </div>
      </el-card>
    </div>

    <div v-if="!loading && !error && items.length" class="pager">
      <el-button :disabled="page <= 1" @click="prevPage">上一页</el-button>
      <el-button type="primary" plain>第 {{ page }} / {{ totalPages }} 页（共 {{ totalCount }} 篇）</el-button>
      <el-button :disabled="page >= totalPages" @click="nextPage">下一页</el-button>
    </div>

    <!-- 草稿编辑对话框 -->
    <el-dialog
      v-model="composeOpen"
      title="编辑草稿"
      width="min(520px, 100% - 2 * var(--space-md))"
      :close-on-click-modal="!editorBusy"
      :close-on-press-escape="!editorBusy"
      :show-close="!editorBusy"
      destroy-on-close
    >
      <el-form label-position="top" :disabled="editorBusy">
        <el-form-item label="标题">
          <el-input v-model="composeTitle" maxlength="200" show-word-limit placeholder="标题（必填）" />
        </el-form-item>
        <el-form-item label="正文">
          <el-input v-model="composeBody" type="textarea" :rows="8" maxlength="20000" show-word-limit placeholder="草稿正文（可选）" />
        </el-form-item>
        <el-form-item label="板块">
          <el-button v-if="!forumBoards.length" :loading="boardsLoading" @click="loadBoards">重试加载板块</el-button>
          <el-select v-else v-model="composeBoardId" class="compose-full-select" placeholder="请选择可用板块">
            <el-option v-for="b in forumBoards" :key="b.id" :label="b.title" :value="b.id" />
          </el-select>
        </el-form-item>
        <el-form-item label="标签">
          <el-select
            v-model="composeTags"
            class="compose-full-select"
            multiple
            remote
            filterable
            allow-create
            default-first-option
            :remote-method="onTagSearch"
            :loading="tagSuggestionsLoading"
            :reserve-keyword="false"
            placeholder="可选，最多 10 个"
            @change="onComposeTagsChange"
          >
            <el-option v-for="t in tagSuggestions" :key="t" :label="t" :value="t" />
          </el-select>
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button :disabled="editorBusy" @click="composeOpen = false">取消</el-button>
        <el-button :disabled="editorBusy || !boardReady" :loading="composeSavingDraft" @click="saveDraft">保存草稿</el-button>
        <el-button type="primary" :disabled="editorBusy || !boardReady" :loading="composeSubmitting" @click="submitCompose">发布</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.me-section {
  display: flex;
  flex-direction: column;
  gap: var(--space-md);
}

.me-title {
  margin: 0;
  font-size: var(--font-xl);
  font-weight: 700;
  line-height: 1.4;
}

.list-error,
.list-empty {
  color: var(--text-secondary);
  padding: var(--space-md);
  font-size: var(--font-sm);
  line-height: var(--line-height);
}

.draft-list {
  display: flex;
  flex-direction: column;
  gap: var(--space-md);
}

.draft-card {
  border-radius: var(--radius-lg);
}

.draft-header {
  display: flex;
  align-items: center;
  gap: var(--space-sm);
  margin-bottom: var(--space-sm);
}

.draft-title {
  font-size: var(--font-lg);
  font-weight: 700;
  line-height: 1.4;
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--color-primary);
  cursor: pointer;
  outline: none;
}

.draft-title:focus-visible {
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--color-primary) 35%, transparent);
  border-radius: var(--radius-sm);
}

.draft-title[aria-busy='true'] {
  opacity: 0.6;
  cursor: wait;
}

.draft-tags {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
  margin-bottom: var(--space-sm);
}

.draft-meta {
  display: flex;
  gap: var(--space-md);
  margin-bottom: var(--space-md);
}

.draft-time {
  font-size: var(--font-xs);
  color: var(--text-secondary);
}

.draft-actions {
  display: flex;
  gap: var(--space-sm);
  flex-wrap: wrap;
}

.pager {
  display: flex;
  justify-content: center;
  gap: var(--space-12);
  flex-wrap: wrap;
}

.compose-full-select {
  width: 100%;
}
</style>
