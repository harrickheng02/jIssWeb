<script setup lang="ts">
import { ref, watch } from 'vue'
import { getPointsBalance, getPointsHistory, type PointsHistoryItem } from '@/api/accounting'
import PointsGuide from './PointsGuide.vue'
import { useAuthStore } from '@/stores/auth'

const auth = useAuthStore()
const balance = ref<number>()
const history = ref<PointsHistoryItem[]>([])
const loading = ref(false)
const error = ref(false)
const more = ref(false)
const size = 10
let page = 1
let current = () => false

const typeLabel: Record<string, string> = {
  accusation_hit: '指认命中',
  accusation_miss: '指认失误',
  warmup_pack: '热身包',
  monthly_decay: '月度衰减',
  decay: '月度衰减',
  'skill_purchase:behavior_scan': '购买行为扫描',
  'skill_purchase:death_shield': '购买免死护盾',
  'skill_purchase:public_inquiry': '购买公开质询',
}
const time = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })

async function load() {
  const valid = current
  if (!valid() || loading.value) return
  error.value = false
  loading.value = true
  try {
    const [b, h] = await Promise.all([page === 1 ? getPointsBalance() : null, getPointsHistory(page, size)])
    if (!valid()) return
    if ((b && (!b.success || !b.data)) || !h.success || !h.data) {
      error.value = true
      return
    }
    if (b?.data) balance.value = b.data.balance
    history.value.push(...h.data)
    more.value = h.data.length === size
    page++
  } catch {
    if (valid()) error.value = true
  } finally {
    if (valid()) loading.value = false
  }
}

watch(() => auth.sessionVersion, (version, _, onCleanup) => {
  let active = true
  onCleanup(() => { active = false })
  current = () => active && auth.isCurrentSession(version) && !!auth.sub
  page = 1
  history.value = []
  balance.value = undefined
  loading.value = error.value = more.value = false
  if (current()) void load()
}, { immediate: true })
</script>

<template>
  <section class="forum-card points-panel" :aria-busy="loading">
    <header>
      <div>
        <h2>侦探积分</h2>
        <strong v-if="balance !== undefined">{{ balance }} 积分</strong>
      </div>
      <nav aria-label="积分相关">
        <RouterLink :to="{ name: 'me-seasons' }">侦探赛季</RouterLink>
        <RouterLink :to="{ name: 'skills' }">前往技能商店 →</RouterLink>
      </nav>
    </header>

    <h3>积分明细</h3>
    <ul v-if="history.length">
      <li v-for="(item, index) in history" :key="index">
        <div>
          <span>{{ typeLabel[item.type] ?? '积分调整' }}</span>
          <time :datetime="item.occurredAtUtc">{{ time.format(new Date(item.occurredAtUtc)) }}</time>
        </div>
        <div class="amount">
          <b :class="{ gain: item.delta > 0 }">{{ item.delta > 0 ? '+' : '' }}{{ item.delta }}</b>
          <span>余额 {{ item.balanceAfter }}</span>
        </div>
      </li>
    </ul>
    <div v-if="error" class="hint" role="alert">
      暂时无法加载积分明细
      <el-button type="primary" link @click="load">重试</el-button>
    </div>
    <p v-else-if="loading" class="hint" role="status">正在加载积分明细…</p>
    <template v-else-if="!history.length">
      <p class="hint">暂无积分流水</p>
      <PointsGuide v-if="balance === 0" />
    </template>
    <div v-else-if="more" class="hint">
      <el-button type="primary" plain @click="load">加载更多</el-button>
    </div>
  </section>
</template>

<style scoped>
.points-panel { color: var(--text-primary); font-size: var(--font-sm); }
header, li {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: var(--space-md);
}
header { flex-wrap: wrap; }
nav { display: flex; flex-wrap: wrap; gap: var(--space-12); }
h2, h3, ul, p { margin: 0; padding: 0; }
h2 { font-size: var(--font-sm); color: var(--text-secondary); font-weight: 500; }
h3 { margin-top: var(--space-lg); margin-bottom: var(--space-sm); font-size: var(--font-md); }
strong, b { font-variant-numeric: tabular-nums; }
strong { display: block; margin-top: var(--space-xs); font-size: var(--font-xxl); }
a, .gain { color: var(--color-primary); }
a { text-decoration: none; }
a:hover { text-decoration: underline; }
li { border-top: 1px solid var(--border-color); padding: var(--space-12) 0; }
li div { display: grid; gap: var(--space-xs); }
time, .amount span { color: var(--text-secondary); font-size: var(--font-xs); }
.amount { text-align: right; font-size: var(--font-md); }
.hint { text-align: center; color: var(--text-secondary); padding: var(--space-md) 0; }
</style>
