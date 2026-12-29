<script setup lang="ts">
import { computed, onScopeDispose, ref, watch } from 'vue'
import { Refresh } from '@element-plus/icons-vue'
import { decideResearch, listResearch, type ResearchRequest, type ResearchStatus } from '@/api/externalAccess'
import { useAuthStore } from '@/stores/auth'

const auth = useAuthStore()
const session = auth.sessionVersion
const filters: Record<ResearchStatus, string> = { pending: '待审核', approved: '已授权', revoked: '已关闭' }
const stamp = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })
const status = ref<ResearchStatus>('pending')
const query = ref('')
const reference = computed(() => query.value.trim().toLowerCase())
const incomplete = computed(() => !!reference.value && !/^[a-f0-9]{32}$/.test(reference.value))
const rows = ref<ResearchRequest[]>([])
const page = ref(1)
const total = ref(0)
const pages = computed(() => Math.max(1, Math.ceil(total.value / 20)))
const pending = ref<{ row: ResearchRequest; action: 'approve' | 'revoke' }>()
const busy = ref(false)
const loading = ref(false)
const error = ref('')
const notice = ref('')
let epoch = 0
const current = (request: number) => request === epoch && auth.canAdmin && auth.isCurrentSession(session)

async function load(filter: ResearchStatus, target: number, message = '') {
  if (busy.value) return
  const request = ++epoch
  pending.value = undefined
  loading.value = true
  rows.value = []
  error.value = ''
  notice.value = message
  status.value = filter
  page.value = target
  if (incomplete.value) {
    loading.value = false
    return
  }
  const id = reference.value
  const result = id ? await listResearch(filter, target, id) : await listResearch(filter, target)
  if (!current(request)) return
  loading.value = false
  if (!result.success || !result.data) {
    error.value = result.code === 'FORBIDDEN' ? '已无管理权限，请重新登录。' : '暂时无法读取研究申请。'
    return
  }
  // 旧版本的服务可能忽略编号筛选。核对结果后才展示审批操作。
  if (id && (result.data.totalCount > 1 || result.data.items.some(r => r.requestId !== id || r.status !== filter))) {
    error.value = '返回的申请与筛选不符，请刷新后再试。'
    return
  }
  total.value = result.data.totalCount
  if (target > pages.value) {
    await load(filter, pages.value, message)
    return
  }
  rows.value = result.data.items
}

async function confirm() {
  if (!pending.value || busy.value) return
  const { row, action } = pending.value
  if (row.status === 'revoked') return
  const request = ++epoch
  busy.value = true
  notice.value = ''
  const result = await decideResearch(row.requestId, action, row.status)
  if (!current(request)) return
  busy.value = false
  const message = result.success
    ? action === 'approve' ? '已批准研究申请。' : row.status === 'pending' ? '申请已关闭。' : '已撤销下载授权。'
    : result.code === 'CHANGED' ? '申请状态已变化，请重新核对。' : '未能确认处理结果，请核对申请状态。'
  await load(status.value, page.value, message)
}

watch(reference, () => { void load(status.value, 1) })
onScopeDispose(() => { epoch++ })
void load('pending', 1)
</script>

<template>
  <header class="access-line">
    <h2>研究申请</h2>
    <el-button type="primary" link :icon="Refresh" :disabled="busy || loading" @click="load(status, page)">刷新</el-button>
  </header>
  <p class="access-note">请与申请人核对完整编号，昵称可能重复。批准后，该账号可下载已公布的周汇总。撤销后无法再下载。</p>
  <div class="access-search">
    <label for="research-reference">申请编号</label>
    <input
      id="research-reference" v-model="query" type="search" autocomplete="off" spellcheck="false" :disabled="busy"
      placeholder="粘贴完整编号查找" :aria-invalid="incomplete"
    />
    <el-button v-if="query" :disabled="busy" link type="primary" @click="query = ''">清除编号</el-button>
  </div>
  <nav class="access-filters" aria-label="研究申请状态">
    <button
      v-for="(label, filter) in filters" :key="filter" type="button" :disabled="busy"
      :aria-pressed="filter === status" @click="load(filter, 1)"
    >{{ label }}</button>
  </nav>
  <p v-if="notice" class="access-notice" role="status">{{ notice }}</p>
  <div v-if="error" role="alert" class="access-empty">
    {{ error }} <el-button type="primary" link @click="load(status, page)">重试</el-button>
  </div>
  <p v-else-if="incomplete" class="access-empty" role="status">请填写完整的 32 位申请编号。</p>
  <p v-else-if="loading" class="access-empty" role="status">正在读取研究申请…</p>
  <p v-else-if="reference && !rows.length" class="access-empty" role="status">当前状态下没有匹配的申请，请核对编号或切换状态。</p>
  <p v-else-if="!rows.length" class="access-empty" role="status">暂无{{ filters[status] }}的申请</p>
  <template v-else>
    <p class="access-detail">共 {{ total }} 份申请</p>
    <article v-for="row in rows" :key="row.requestId" class="access-row">
      <div class="access-line">
        <div>
          <h3>{{ row.displayName }}</h3>
          <p class="access-detail">申请编号 <code>{{ row.requestId }}</code></p>
          <p class="access-detail">
            申请于 {{ stamp.format(new Date(row.requestedAtUtc)) }}
            <span v-if="row.decidedAtUtc"> · 处理于 {{ stamp.format(new Date(row.decidedAtUtc)) }}</span>
          </p>
        </div>
        <div v-if="pending?.row !== row && row.status !== 'revoked'" class="access-actions">
          <el-button v-if="row.status === 'pending'" type="primary" :disabled="busy" @click="pending = { row, action: 'approve' }">批准</el-button>
          <el-button type="danger" plain :disabled="busy" @click="pending = { row, action: 'revoke' }">{{ row.status === 'pending' ? '不批准' : '撤销授权' }}</el-button>
        </div>
      </div>
      <div v-if="pending?.row === row" class="access-confirm">
        <p v-if="pending.action === 'approve'">已核对申请编号，允许该账号下载研究数据。</p>
        <p v-else-if="row.status === 'pending'">本次申请将关闭，申请人可以重新提交。</p>
        <p v-else>新下载将被拦截，已下载的文件无法收回。</p>
        <div class="access-actions">
          <el-button :type="pending.action === 'approve' ? 'primary' : 'danger'" :loading="busy" @click="confirm">
            {{ pending.action === 'approve' ? '确认批准' : row.status === 'pending' ? '确认不批准' : '确认撤销' }}
          </el-button>
          <el-button :disabled="busy" @click="pending = undefined">取消</el-button>
        </div>
      </div>
    </article>
    <nav v-if="pages > 1" class="access-actions" aria-label="申请翻页">
      <el-button :disabled="busy || page === 1" @click="load(status, page - 1)">上一页</el-button>
      <span>{{ page }} / {{ pages }}</span>
      <el-button :disabled="busy || page === pages" @click="load(status, page + 1)">下一页</el-button>
    </nav>
  </template>
</template>
