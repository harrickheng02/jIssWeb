<script setup lang="ts">
import { ref, reactive, onMounted, watch, onBeforeUnmount } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import type { FormInstance, FormRules } from 'element-plus'
import type { BlockedWordDto } from '@/api/clients'
import { useAdminBlockedWords } from '@/composables/useAdminBlockedWords'

const { loading, words, totalCount, loadWords: fetchWords, createWord, updateWord, deleteWord } =
  useAdminBlockedWords()

const page = ref(1)
const pageSize = ref(20)
const filterEnabled = ref('')
const searchQ = ref('')
let searchDebounceTimer: ReturnType<typeof setTimeout> | null = null

async function loadWords() {
  const params: { page: number; pageSize: number; q?: string; isEnabled?: boolean } = {
    page: page.value,
    pageSize: pageSize.value,
  }
  if (filterEnabled.value === 'enabled') params.isEnabled = true
  else if (filterEnabled.value === 'disabled') params.isEnabled = false
  if (searchQ.value.trim()) params.q = searchQ.value.trim()
  const res = await fetchWords(params)
  if (!res.success) ElMessage.error(res.message ?? '加载失败')
}

watch(filterEnabled, () => {
  page.value = 1
  void loadWords()
})

watch(searchQ, () => {
  if (searchDebounceTimer) clearTimeout(searchDebounceTimer)
  searchDebounceTimer = setTimeout(() => {
    page.value = 1
    void loadWords()
  }, 300)
})

onBeforeUnmount(() => {
  if (searchDebounceTimer) clearTimeout(searchDebounceTimer)
})

function onPageChange(p: number) {
  page.value = p
  void loadWords()
}

onMounted(() => void loadWords())

function formatTime(iso: string) {
  if (!iso) return '—'
  const date = new Date(iso)
  return Number.isNaN(date.getTime()) ? iso : date.toLocaleString('zh-CN')
}

const dialogVisible = ref(false)
const editingId = ref<string | null>(null)
const formRef = ref<FormInstance>()
const form = reactive({ word: '' })
const formError = ref('')
const submitting = ref(false)

const formRules: FormRules = {
  word: [
    { required: true, message: '请输入屏蔽词', trigger: 'blur' },
    { whitespace: true, message: '屏蔽词不能全为空白', trigger: 'blur' },
    { max: 64, message: '屏蔽词不能超过 64 个字符', trigger: 'blur' },
  ],
}

function openCreateDialog() {
  editingId.value = null
  form.word = ''
  formError.value = ''
  dialogVisible.value = true
}

function openEditDialog(row: BlockedWordDto) {
  editingId.value = row.id
  form.word = row.word
  formError.value = ''
  dialogVisible.value = true
}

async function submitSave() {
  if (!formRef.value) return
  const valid = await formRef.value.validate().catch(() => false)
  if (!valid) return
  submitting.value = true
  formError.value = ''
  try {
    const res = editingId.value
      ? await updateWord(editingId.value, { word: form.word.trim() })
      : await createWord(form.word.trim())
    if (res.success) {
      ElMessage.success(editingId.value ? '屏蔽词已更新' : '屏蔽词已添加')
      dialogVisible.value = false
      void loadWords()
    } else if (res.code === 'BLOCKED_WORD_CONFLICT') {
      formError.value = '该屏蔽词已存在（不区分大小写与首尾空白）'
    } else if (res.code === 'INVALID_BLOCKED_WORD') {
      formError.value = '屏蔽词不能为空且不能超过 64 个字符'
    } else {
      formError.value = res.message ?? '保存失败'
    }
  } catch (e) {
    formError.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    submitting.value = false
  }
}

async function handleToggle(row: BlockedWordDto) {
  if (row.isEnabled) {
    try {
      await ElMessageBox.confirm(
        `确定停用屏蔽词「${row.word}」？停用后新提交的内容不会再因该词被拦截。`,
        '停用屏蔽词',
        { confirmButtonText: '确定停用', cancelButtonText: '取消', type: 'warning' },
      )
    } catch {
      return
    }
  }
  try {
    const res = await updateWord(row.id, { isEnabled: !row.isEnabled })
    if (res.success) {
      ElMessage.success(row.isEnabled ? '屏蔽词已停用' : '屏蔽词已启用')
      void loadWords()
    } else {
      ElMessage.error(res.message ?? '操作失败')
    }
  } catch (e) {
    ElMessage.error(e instanceof Error ? e.message : '网络异常')
  }
}

async function handleDelete(row: BlockedWordDto) {
  try {
    await ElMessageBox.confirm(
      `确定删除屏蔽词「${row.word}」？删除后无法恢复，如需暂停拦截可先选择停用。`,
      '删除屏蔽词',
      { confirmButtonText: '确定删除', cancelButtonText: '取消', type: 'error' },
    )
  } catch {
    return
  }
  try {
    const res = await deleteWord(row.id)
    if (res.success) {
      ElMessage.success('屏蔽词已删除')
      void loadWords()
    } else {
      ElMessage.error(res.message ?? '删除失败')
    }
  } catch (e) {
    ElMessage.error(e instanceof Error ? e.message : '网络异常')
  }
}
</script>

<template>
  <div class="admin-blocked-words">
    <div class="admin-blocked-words__header">
      <el-button type="primary" @click="openCreateDialog">新增屏蔽词</el-button>
    </div>

    <div class="admin-blocked-words__filters">
      <el-select
        v-model="filterEnabled"
        placeholder="全部状态"
        clearable
        class="admin-blocked-words__filter-status"
      >
        <el-option label="全部" value="" />
        <el-option label="启用" value="enabled" />
        <el-option label="停用" value="disabled" />
      </el-select>
      <el-input
        v-model="searchQ"
        placeholder="搜索屏蔽词…"
        clearable
        class="admin-blocked-words__filter-search"
      />
    </div>

    <el-table v-loading="loading" :data="words" class="admin-blocked-words__table">
      <el-table-column label="屏蔽词" prop="word" min-width="180" />
      <el-table-column label="状态" width="100">
        <template #default="{ row }">
          <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">
            {{ row.isEnabled ? '启用' : '停用' }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column label="创建人" prop="createdBy" min-width="140" />
      <el-table-column label="创建时间" min-width="190">
        <template #default="{ row }">{{ formatTime(row.createdAtUtc) }}</template>
      </el-table-column>
      <el-table-column label="操作" width="240" fixed="right" align="center" header-align="center">
        <template #default="{ row }">
          <el-button size="small" @click="openEditDialog(row)">编辑</el-button>
          <el-button
            size="small"
            :type="row.isEnabled ? 'warning' : 'success'"
            @click="handleToggle(row)"
          >
            {{ row.isEnabled ? '停用' : '启用' }}
          </el-button>
          <el-button size="small" type="danger" @click="handleDelete(row)">删除</el-button>
        </template>
      </el-table-column>
    </el-table>

    <div class="admin-blocked-words__pagination">
      <el-pagination
        :current-page="page"
        :page-size="pageSize"
        :total="totalCount"
        layout="total, prev, pager, next"
        @current-change="onPageChange"
      />
    </div>

    <el-dialog v-model="dialogVisible" :title="editingId ? '编辑屏蔽词' : '新增屏蔽词'" width="480px">
      <el-form ref="formRef" :model="form" :rules="formRules" label-width="88px">
        <el-form-item label="屏蔽词" prop="word">
          <el-input
            v-model="form.word"
            maxlength="64"
            show-word-limit
            placeholder="不区分大小写与首尾空白，最长 64 字符"
            @keyup.enter="submitSave"
          />
        </el-form-item>
        <div v-if="formError" class="admin-blocked-words__form-error">{{ formError }}</div>
      </el-form>
      <template #footer>
        <el-button @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submitSave">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.admin-blocked-words {
  max-width: 1100px;
}

.admin-blocked-words__header {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  margin-bottom: var(--space-16);
}

.admin-blocked-words__filters {
  display: flex;
  gap: var(--space-12);
  margin-bottom: var(--space-16);
}

.admin-blocked-words__filter-status {
  width: 140px;
}

.admin-blocked-words__filter-search {
  width: 240px;
}

.admin-blocked-words__table {
  width: 100%;
  border: 1px solid var(--border-color);
  border-radius: var(--radius-md);
}

.admin-blocked-words__pagination {
  display: flex;
  justify-content: flex-end;
  margin-top: var(--space-16);
}

.admin-blocked-words__form-error {
  color: var(--el-color-danger);
  font-size: var(--font-sm);
  margin-top: var(--space-4);
}
</style>
