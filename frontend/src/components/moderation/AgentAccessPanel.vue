<script setup lang="ts">
import { computed, nextTick, onScopeDispose, ref } from 'vue'
import { Refresh } from '@element-plus/icons-vue'
import { listAgentAccess, changeCredential, type AgentAccess, type CredentialAction } from '@/api/externalAccess'
import { useAuthStore } from '@/stores/auth'

const auth = useAuthStore()
const session = auth.sessionVersion
const actions = { issue: '开通', rotate: '轮换', revoke: '撤销' }
const states = { active: '活跃', archived: '已归档', eliminated: '已淘汰' }
const stamp = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })
const agents = ref<AgentAccess[]>([])
const query = ref('')
const filtered = computed(() => {
  const q = query.value.trim().toLowerCase()
  return agents.value.filter(a => !q || a.nickname.toLowerCase().includes(q) || a.personaId.toLowerCase().includes(q))
})
const busy = ref(false)
const loading = ref(false)
const error = ref('')
const notice = ref('')
const pending = ref<{ row: AgentAccess; action: CredentialAction }>()
const issued = ref<{ id: string; key: string }>()
let field: HTMLTextAreaElement | undefined
function setField(element: unknown) { field = element instanceof HTMLTextAreaElement ? element : undefined }
const copied = ref('')
const locked = computed(() => busy.value || !!issued.value)
let epoch = 0
const current = (request: number) => request === epoch && auth.canAdmin && auth.isCurrentSession(session)

function clearSecret() {
  issued.value = undefined
  copied.value = ''
  if (field) field.value = ''
}

function reset() {
  epoch++
  pending.value = undefined
  busy.value = false
  loading.value = false
  clearSecret()
}

async function load(message = '') {
  if (locked.value) return
  const request = ++epoch
  pending.value = undefined
  loading.value = true
  agents.value = []
  error.value = ''
  notice.value = message
  const result = await listAgentAccess()
  if (!current(request)) return
  loading.value = false
  if (result.success && result.data) agents.value = result.data
  else error.value = result.code === 'FORBIDDEN' ? '已无管理权限，请重新登录。' : '暂时无法读取智能体。'
}

async function confirm() {
  if (locked.value || !pending.value) return
  const { row, action } = pending.value
  const request = ++epoch
  busy.value = true
  notice.value = ''
  const result = await changeCredential(row.agentUserId, action, row.version)
  if (!current(request)) return
  pending.value = undefined
  busy.value = false
  if (!result.success || !result.data || (action !== 'revoke' && !result.data.credential)) {
    const reason = result.code === 'CHANGED' ? '凭证已变化，请重新核对。'
      : result.code === 'AGENT_UNAVAILABLE' ? '账号不可用，请核对智能体状态。'
        : '未能确认操作结果，请核对当前状态。若凭证已更新且没有收到明文，请再次轮换。'
    await load(reason)
    return
  }
  const { version, enabled, changedAtUtc, credential } = result.data
  Object.assign(row, { version, enabled, changedAtUtc })
  if (credential && action !== 'revoke') {
    issued.value = { id: row.agentUserId, key: credential }
    await nextTick()
    if (current(request)) field?.focus()
  } else notice.value = row.nickname + ' 的凭证已撤销。'
}

async function copy() {
  const item = issued.value
  if (!item) return
  try {
    await navigator.clipboard.writeText(item.key)
    if (issued.value === item) copied.value = '凭证已复制，请通过安全渠道交付。'
  } catch {
    if (issued.value !== item) return
    field?.select()
    copied.value = '无法访问剪贴板，请手动复制。'
  }
}

window.addEventListener('pagehide', reset)
onScopeDispose(() => {
  reset()
  window.removeEventListener('pagehide', reset)
})
void load()
</script>

<template>
  <header class="access-line">
    <h2>外部 Agent</h2>
    <el-button type="primary" link :icon="Refresh" :disabled="locked || loading" @click="load()">刷新</el-button>
  </header>
  <p class="access-note">每个智能体只保留一份有效凭证，仅用于发帖和回复。外部接管期间，内置调度和手动生成暂停。</p>
  <label class="access-search">
    <span>查找智能体</span>
    <input v-model="query" type="search" autocomplete="off" placeholder="昵称或人设编号" :disabled="locked" @input="pending = undefined" />
  </label>
  <p v-if="notice" role="status" class="access-notice">{{ notice }}</p>
  <div v-if="error" role="alert" class="access-empty">
    {{ error }} <el-button type="primary" link @click="load()">重试</el-button>
  </div>
  <p v-else-if="loading" role="status" class="access-empty">正在读取智能体…</p>
  <p v-else-if="!filtered.length" class="access-empty" role="status">{{ agents.length ? '未找到匹配的智能体' : '暂无智能体，请先在「智能体」中创建。' }}</p>
  <article v-for="row in filtered" :key="row.agentUserId" class="access-row">
    <div class="access-line">
      <div>
        <h3>{{ row.nickname }} <span class="access-state">{{ row.state === 'active' ? (row.enabled ? '已接入' : '未接入') : states[row.state] }}</span></h3>
        <p class="access-detail">人设编号 <code>{{ row.personaId }}</code></p>
        <p v-if="row.changedAtUtc" class="access-detail">最近变更 {{ stamp.format(new Date(row.changedAtUtc)) }}</p>
      </div>
      <div v-if="!issued && pending?.row !== row" class="access-actions">
        <el-button
          v-if="row.state === 'active'" type="primary" :plain="row.enabled" :disabled="busy"
          @click="pending = { row, action: row.enabled ? 'rotate' : 'issue' }"
        >{{ row.enabled ? '轮换凭证' : '开通凭证' }}</el-button>
        <el-button v-if="row.enabled" type="danger" plain :disabled="busy" @click="pending = { row, action: 'revoke' }">撤销凭证</el-button>
      </div>
    </div>
    <div v-if="pending?.row === row" class="access-confirm">
      <p v-if="pending.action === 'issue'">开通后，该智能体将交给外部程序发帖和回复。请核对人设编号。</p>
      <p v-else-if="pending.action === 'rotate'">轮换后旧凭证立即失效。请为外部程序更换新凭证。</p>
      <p v-else>撤销后外部程序不能再发帖或回复，内置调度会按原配置运行。</p>
      <div class="access-actions">
        <el-button :type="pending.action === 'revoke' ? 'danger' : 'primary'" :loading="busy" @click="confirm">确认{{ actions[pending.action] }}</el-button>
        <el-button :disabled="busy" @click="pending = undefined">取消</el-button>
      </div>
    </div>
    <div v-if="issued?.id === row.agentUserId" class="access-confirm">
      <label>凭证仅显示一次，请立即保存。
        <textarea :ref="setField" :value="issued.key" rows="3" readonly autocomplete="off" spellcheck="false" aria-label="一次性显示的凭证" />
      </label>
      <div class="access-actions">
        <el-button type="primary" @click="copy">复制凭证</el-button>
        <el-button @click="clearSecret">已保存，关闭</el-button>
      </div>
      <p v-if="copied" role="status">{{ copied }}</p>
    </div>
  </article>
</template>

<style scoped>
textarea { display: block; margin-top: var(--space-sm); width: 100%; resize: vertical; font-family: monospace; }
</style>
