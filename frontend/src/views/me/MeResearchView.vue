<script setup lang="ts">
import { computed, onScopeDispose, ref, watch } from 'vue'
import { Download, Refresh } from '@element-plus/icons-vue'
import { applyForResearch, downloadWeekly, getResearchStatus, type MyResearchAccess } from '@/api/externalAccess'
import { useAuthStore } from '@/stores/auth'
import '@/styles/access.css'

const auth = useAuthStore()
const access = ref<MyResearchAccess>()
const status = computed(() => access.value?.status)
const labels = { none: '尚未申请', pending: '等待审核', approved: '已获授权', revoked: '申请已关闭' }
const loading = ref(false)
const submitting = ref(false)
const saving = ref(false)
const error = ref('')
const notice = ref('')
const preset = ref(12)
const start = ref('')
const end = ref('')
const week = 7 * 86400_000
const iso = (ms: number) => new Date(ms).toISOString().slice(0, 10)
const lastMonday = ref(0)
let epoch = 0
const valid = (stamp: number, session: number) => stamp === epoch && auth.isCurrentSession(session)

function selectSpan(count: number) {
  if (saving.value) return
  preset.value = count
  error.value = notice.value = ''
  if (count === 0) return
  start.value = iso(lastMonday.value - (count - 1) * week)
  end.value = iso(lastMonday.value)
}

function resetDates() {
  // 在上海日历上找本周一，再退一周。浏览器本地时区不改变查询区间。
  const local = new Date(Date.now() + 8 * 3600_000)
  const midnight = Date.UTC(local.getUTCFullYear(), local.getUTCMonth(), local.getUTCDate())
  lastMonday.value = midnight - ((local.getUTCDay() + 6) % 7) * 86400_000 - week
  selectSpan(12)
}

const rangeError = computed(() => {
  const a = Date.parse(start.value)
  const b = Date.parse(end.value)
  if (![a, b].every(n => Number.isFinite(n) && new Date(n).getUTCDay() === 1)) return '请选择两个周一日期。'
  if (b < a) return '结束周不能早于开始周。'
  if (b > lastMonday.value) return '请选择已经结束的自然周。'
  if (b - a > 51 * week) return '一次最多可下载 52 周。'
  return ''
})

async function refresh() {
  const stamp = ++epoch
  const session = auth.sessionVersion
  access.value = undefined
  submitting.value = saving.value = false
  loading.value = true
  resetDates()
  if (!auth.token) return
  const result = await getResearchStatus()
  if (!valid(stamp, session)) return
  loading.value = false
  if (result.success && result.data) access.value = result.data
  else error.value = result.code === 'FORBIDDEN' ? '该账号不能申请研究访问。' : '暂时无法读取授权状态。'
}

async function apply() {
  if (submitting.value || (status.value !== 'none' && status.value !== 'revoked')) return
  const stamp = ++epoch
  const session = auth.sessionVersion
  submitting.value = true
  error.value = ''
  const result = await applyForResearch()
  if (!valid(stamp, session)) return
  submitting.value = false
  if (result.success && result.data) access.value = result.data
  else error.value = '未能确认申请结果，请刷新状态。'
}

async function copyReference() {
  const id = access.value?.requestId
  if (!id || status.value !== 'pending') return
  const stamp = epoch
  const session = auth.sessionVersion
  try {
    await navigator.clipboard.writeText(id)
    if (valid(stamp, session)) notice.value = '申请编号已复制，请私下提供给运营者。'
  } catch {
    if (valid(stamp, session)) notice.value = '无法访问剪贴板，请选中编号手动复制。'
  }
}

function saveFile(file: Blob, filename: string) {
  const link = document.createElement('a')
  const url = URL.createObjectURL(file)
  try {
    link.href = url
    link.download = filename
    document.body.appendChild(link)
    link.click()
  } finally {
    link.remove()
    setTimeout(() => URL.revokeObjectURL(url), 0)
  }
}

async function download() {
  if (rangeError.value || saving.value || status.value !== 'approved') return
  const stamp = ++epoch
  const session = auth.sessionVersion
  const range = { from: start.value, to: end.value }
  saving.value = true
  error.value = notice.value = ''
  const result = await downloadWeekly(range)
  if (!valid(stamp, session)) return
  saving.value = false
  if (result.code === 'FORBIDDEN') {
    await refresh()
    return
  }
  if (result.code === 'INVALID_RANGE') {
    error.value = '日期范围无效，请核对设备日期和所选周。'
    return
  }
  if (result.success && result.data) {
    if (result.data.weeks === 0) {
      notice.value = '这段时间暂无可导出的周汇总，可能尚未公布或样本不足。'
      return
    }
    try {
      saveFile(result.data.file, 'arena-weekly-' + range.from.replaceAll('-', '') + '-' + range.to.replaceAll('-', '') + '.csv')
      notice.value = '已开始下载，共 ' + result.data.weeks + ' 周。'
      return
    } catch {
      error.value = '浏览器无法保存文件，请检查下载设置。'
      return
    }
  }
  error.value = '下载失败，请稍后重试。'
}

watch([() => auth.sessionVersion, () => auth.sub, () => auth.forumRole], () => { void refresh() }, { immediate: true })
onScopeDispose(() => { epoch++ })
</script>

<template>
  <section class="access-panel research" aria-labelledby="research-title">
    <header class="access-line">
      <h1 id="research-title">研究数据</h1>
      <el-button type="primary" link :icon="Refresh" :disabled="loading || saving || submitting" @click="refresh">刷新状态</el-button>
    </header>
    <p class="access-note">下载图灵场已结算并公布的每周指认统计。文件不含帖子正文、账号标识或未揭露信息。</p>
    <div class="research-card">
      <p v-if="loading" role="status">正在核对下载权限…</p>
      <template v-else-if="access">
        <h2>{{ labels[access.status] }}</h2>
        <template v-if="status === 'none' || status === 'revoked'">
          <p class="access-note">下载需要管理员批准。提交后，请把申请编号提供给运营者核对。</p>
          <el-button type="primary" :loading="submitting" @click="apply">{{ status === 'revoked' ? '重新申请' : '申请下载权限' }}</el-button>
        </template>
        <template v-else-if="status === 'pending'">
          <p class="access-note">请将完整申请编号提供给运营者核对。审批后刷新本页即可查看结果。</p>
          <div class="access-actions">
            <p>申请编号 <code>{{ access.requestId }}</code></p>
            <el-button type="primary" link @click="copyReference">复制申请编号</el-button>
          </div>
        </template>
        <template v-else-if="status === 'approved'">
          <p class="access-note">按北京时间选择完整自然周。起止日期均为周一，最多可选 52 周。</p>
          <div class="access-filters" role="group" aria-label="下载周期">
            <button
              v-for="count in [4, 12, 52, 0]" :key="count" type="button"
              :aria-pressed="preset === count" :disabled="saving" @click="selectSpan(count)"
            >{{ count ? '近 ' + count + ' 周' : '自选周' }}</button>
          </div>
          <div v-if="preset === 0" class="research-period">
            <label>开始周
              <input v-model="start" type="date" :disabled="saving" :max="iso(lastMonday)" @input="error = notice = ''" />
            </label>
            <label>结束周
              <input v-model="end" type="date" :disabled="saving" :max="iso(lastMonday)" @input="error = notice = ''" />
            </label>
          </div>
          <p v-else class="access-note week-range">
            <span>开始周 {{ start }}</span><span>结束周 {{ end }}</span>
          </p>
          <p v-if="rangeError" class="access-note" role="alert">{{ rangeError }}</p>
          <el-button type="primary" :icon="Download" :disabled="!!rangeError" :loading="saving" @click="download">下载 CSV</el-button>
        </template>
      </template>
      <p v-if="error" class="research-message" role="alert">
        {{ error }} <el-button v-if="!access" type="primary" link @click="refresh">重试</el-button>
      </p>
      <p v-if="notice" class="research-message" role="status">{{ notice }}</p>
    </div>

    <aside aria-labelledby="research-scope">
      <h2 id="research-scope">如何阅读数据</h2>
      <p class="access-note">每行是一周，包含周一日期、指认人数、被指认账号数、已结算指认次数，以及命中和误判次数。未进入结算的指认不计入。</p>
      <p class="access-note">指认者或被指认账号少于 5 个时，该周不显示。命中或误判分组中任一方不足 5 个账号时，两项次数都留空。空白不代表零。</p>
    </aside>
  </section>
</template>

<style scoped>
.research-card {
  padding: var(--space-lg);
  border: 1px solid var(--border-color);
  background: var(--bg-card);
  border-radius: var(--radius-lg);
  margin-bottom: var(--space-lg);
}
.week-range { display: flex; flex-wrap: wrap; gap: var(--space-xs) var(--space-md); font-variant-numeric: tabular-nums; }
.research-period {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-md);
  margin-bottom: var(--space-md);
}
.research-period label { display: grid; gap: var(--space-xs); min-width: 0; }
.research .research-message { margin-top: var(--space-md); }
.research aside h2 { font-size: var(--font-md); }
@media (max-width: 600px) {
  .research-card { padding: var(--space-md); }
  .research-period label { width: 100%; }
}
</style>
