<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ArrowLeft, ArrowRight, Refresh, Trophy } from '@element-plus/icons-vue'
import { useArenaSeason } from '@/composables/useArenaSeason'

const router = useRouter()
const { period, statement, loading, error, refresh } = useArenaSeason()
const isQuarter = computed(() => period.value === 'quarter' || period.value?.includes('-Q'))
const latest = computed(() => isQuarter.value ? 'quarter' : 'month')
const isLive = computed(() => period.value === latest.value)

const picking = ref(false)
const picked = ref('')
const canJump = computed(() => !!statement.value &&
  /^\d{4}-(?:0[1-9]|1[0-2])$/.test(picked.value) &&
  picked.value >= '0001-01' && picked.value <= statement.value.currentMonth)

watch([period, () => !statement.value], () => { picking.value = false })

function togglePicker() {
  picking.value = !picking.value
  if (!picking.value) return
  picked.value = (isQuarter.value ? statement.value?.months.at(-1)?.period : statement.value?.period) ?? ''
}

function jump() {
  if (!canJump.value) return
  picking.value = false
  step(picked.value)
}

function link(key: string) {
  return { name: 'me-seasons', query: key === 'month' ? {} : { period: key } }
}

function step(key: string | null) {
  if (key) void router.push(link(key))
}

// 往月切到所属季度，往季切到该季最近一个已经开始的月份。
const quarterLink = computed(() => {
  const key = period.value
  if (isQuarter.value && key) return link(key)
  if (!key || isLive.value) return link('quarter')
  return link(key.slice(0, 4) + '-Q' + Math.ceil(Number(key.slice(5)) / 3))
})
const monthLink = computed(() => {
  if (!isQuarter.value && period.value) return link(period.value)
  return link(isLive.value ? 'month' : statement.value?.months.at(-1)?.period ?? 'month')
})

function title(key: string) {
  return key.slice(0, 4) + '年' + (key.includes('Q') ? '第' + key.slice(-1) + '季度' : Number(key.slice(-2)) + '月')
}

function signed(value: number) {
  return value < 0 ? '−' + Math.abs(value) : value ? '+' + value : '0'
}

const status = computed(() => {
  if (statement.value?.status === 'open') return '进行中'
  if (statement.value?.status === 'archived') return '已归档'
  return isQuarter.value ? '已结束 · 待归档' : '已结束'
})
</script>

<template>
  <section class="forum-card seasons" aria-labelledby="season-title" :aria-busy="loading">
    <header>
      <h1 id="season-title">侦探赛季</h1>
      <div class="actions">
        <RouterLink to="/arena/weekly">图灵场周报</RouterLink>
        <RouterLink :to="{ name: 'me-points' }">积分明细</RouterLink>
        <button v-if="statement" type="button" class="icon-button" aria-label="刷新战绩" title="刷新战绩"
          :disabled="loading" @click="refresh">
          <Refresh aria-hidden="true" />
        </button>
      </div>
    </header>

    <nav aria-label="战绩周期">
      <div class="switch">
        <RouterLink :to="monthLink" :class="{ selected: !isQuarter }"
          :aria-current-value="isQuarter ? 'false' : 'page'">月赛季</RouterLink>
        <RouterLink :to="quarterLink" :class="{ selected: isQuarter }"
          :aria-current-value="isQuarter ? 'page' : 'false'">季度战绩</RouterLink>
      </div>
      <div class="actions">
        <button v-if="statement" type="button" :aria-expanded="picking" @click="togglePicker">选择月份</button>
        <RouterLink v-if="!isLive && !error" :to="link(latest)">{{ isQuarter ? '回到本季' : '回到本月' }}</RouterLink>
      </div>
    </nav>
    <form v-if="picking && statement" class="picker" @submit.prevent="jump" @keydown.esc="picking = false">
      <input v-model="picked" aria-label="赛季月份" type="month" min="0001-01"
        :max="statement.currentMonth" required placeholder="YYYY-MM" />
      <button type="submit" :disabled="!canJump">查看月赛季</button>
    </form>

    <p v-if="error === 'invalid'" role="alert" class="notice">
      战绩周期无效，请选择已经开始的月份或季度。
      <RouterLink :to="link('month')">回到本月</RouterLink>
    </p>
    <p v-else-if="error" role="alert" class="notice">
      {{ statement ? '暂时无法刷新，仍显示上次的战绩。' : '暂时无法加载赛季战绩。' }}
      <button type="button" @click="refresh">重试</button>
    </p>
    <p v-else-if="loading && !statement" class="notice" role="status">正在加载赛季战绩…</p>

    <template v-if="statement && error !== 'invalid'">
      <div class="period">
        <button type="button" class="icon-button" :aria-label="isQuarter ? '上一季度' : '上个月'"
          :disabled="!statement.previousPeriod" @click="step(statement.previousPeriod)">
          <ArrowLeft aria-hidden="true" />
        </button>
        <h2 aria-live="polite">
          {{ title(statement.period) }}
          <span class="status" :class="{ live: statement.status === 'open' }">{{ status }}</span>
        </h2>
        <button type="button" class="icon-button" :aria-label="isQuarter ? '下一季度' : '下个月'"
          :disabled="!statement.nextPeriod" @click="step(statement.nextPeriod)">
          <ArrowRight aria-hidden="true" />
        </button>
      </div>

      <div class="result">
        <div v-if="statement.mine || (isQuarter && statement.status === 'open')" class="headline">
          <div>
            我的{{ isQuarter ? '季度' : '赛季' }}得分
            <strong>{{ signed(statement.mine?.score ?? 0) }}<small> 分</small></strong>
          </div>
          <div v-if="statement.mine" class="placement">
            <Trophy aria-hidden="true" />
            <b>第 {{ statement.mine.rank }} 名</b>
            <span>共 {{ statement.participants }} 人</span>
          </div>
          <span v-else>暂无名次</span>
        </div>
        <dl v-if="statement.mine">
          <div>
            <dt>命中 {{ statement.mine.hits }} 笔</dt>
            <dd>{{ signed(statement.mine.earned) }}</dd>
          </div>
          <div>
            <dt>误判扣分 {{ statement.mine.penalties }} 笔</dt>
            <dd>{{ signed(-statement.mine.deducted) }}</dd>
          </div>
        </dl>
        <div v-else class="no-score">
          <b>本期未参赛</b>
          <p v-if="statement.status === 'open'">
            在讨论中匿名标记你怀疑的 AI，揭露后有积分变动就能上榜。
            <RouterLink :to="{ name: 'home' }">去论坛</RouterLink>
          </p>
          <p v-else>本期没有记入你名下的指认收支。</p>
        </div>
      </div>

      <section v-if="isQuarter && statement.months.length" class="breakdown" aria-labelledby="months-heading">
        <h3 id="months-heading">分月战绩</h3>
        <div class="months">
          <RouterLink v-for="month in statement.months" :key="month.period" :to="link(month.period)"
            :aria-label="'查看' + title(month.period) + '赛季'">
            <span>{{ Number(month.period.slice(-2)) }} 月 <ArrowRight aria-hidden="true" /></span>
            <strong>{{ month.hits || month.penalties ? signed(month.score) + ' 分' : '未参赛' }}</strong>
            <small v-if="month.hits || month.penalties">
              命中 {{ signed(month.earned) }} · 扣分 {{ signed(-month.deducted) }}
            </small>
          </RouterLink>
        </div>
      </section>

      <section class="ranking" aria-labelledby="ranking-heading">
        <div class="ranking-heading">
          <h3 id="ranking-heading">匿名积分榜</h3>
          <span>{{ statement.participants }} 人参赛</span>
        </div>
        <table v-if="statement.leaders.length" aria-labelledby="ranking-heading">
          <thead><tr><th>名次</th><th>同分人数</th><th>得分</th></tr></thead>
          <tbody>
            <tr v-for="row in statement.leaders" :key="row.rank" :class="{ matched: row.rank === statement.mine?.rank }">
              <th scope="row">
                {{ row.rank }}
                <span v-if="row.rank === statement.mine?.rank" class="me">我</span>
              </th>
              <td>{{ row.players }} 人</td>
              <td>{{ signed(row.score) }}</td>
            </tr>
          </tbody>
        </table>
        <p v-else class="notice">本期还没有人上榜</p>
        <p v-if="statement.leaders.length" class="hint">展示最高的 10 个分数。同分并列，下一名按人数顺延。</p>
      </section>

      <div class="rules">
        <h3>计分说明</h3>
        <p>按 UTC 自然月和季度统计，只算指认实际获得和扣除的积分。护盾豁免、技能消费、热身包和月度衰减不计入战绩。</p>
        <p>每季结束后归档，新季度从零计分，可消费余额保留。迟到的流水计入原来的月份。</p>
      </div>
    </template>
  </section>
</template>

<style scoped>
.seasons {
  --accent: color-mix(in srgb, var(--color-primary) 78%, var(--text-primary));
  --tint: color-mix(in srgb, var(--color-primary) 7%, var(--bg-card));
  color: var(--text-primary);
  font-size: var(--font-sm);
  line-height: var(--line-height);
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}
h1, h2, h3, dl, dd, p { margin: 0; }
h1 { font-size: var(--font-xl); }
h2 { font-size: var(--font-lg); }
h3 { font-size: var(--font-md); }
a, button { font: inherit; color: var(--accent); cursor: pointer; }
a { text-decoration: none; }
a:hover, .notice button:hover { text-decoration: underline; }
button {
  background: none;
  padding: 0;
  border: 0;
}
button:disabled { color: var(--text-disabled); cursor: default; }
:is(a, button):focus-visible { outline: 2px solid var(--color-primary); outline-offset: 2px; }
svg { width: 1.1em; height: 1.1em; flex: none; }
header, nav, .actions, .switch, .period, h2, .headline, .placement, .ranking-heading, .months span {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: var(--space-sm);
}
header, nav, .headline, .ranking-heading, .months span { justify-content: space-between; }
nav, .period { margin-block: var(--space-md); }
.picker { display: flex; flex-wrap: wrap; gap: var(--space-12); justify-content: end; }
.picker input {
  font: inherit;
  color: var(--text-primary);
  background: var(--bg-card);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-sm);
  padding: var(--space-xs) var(--space-sm);
  min-width: 0;
  max-width: 100%;
}
.switch {
  gap: var(--space-xs);
  border-radius: var(--radius-md);
  background: var(--bg-main);
  padding: var(--space-xs);
}
.switch a {
  padding: var(--space-xs) var(--space-12);
  color: var(--text-secondary);
  border-radius: var(--radius-sm);
}
.switch .selected {
  color: var(--accent);
  font-weight: 600;
  background: var(--bg-card);
  box-shadow: 0 0 0 1px var(--border-color);
}
.period { display: grid; grid-template-columns: auto 1fr auto; }
.period .icon-button { border: 1px solid var(--border-color); }
.icon-button {
  display: inline-grid;
  place-items: center;
  width: calc(var(--space-xl) + var(--space-xs));
  height: calc(var(--space-xl) + var(--space-xs));
  border-radius: var(--radius-md);
}
.icon-button:hover:enabled { background: var(--hover-bg); }
h2 { justify-content: center; gap: var(--space-xs) var(--space-sm); text-align: center; }
.status, .me {
  background: var(--bg-main);
  color: var(--text-secondary);
  font-size: var(--font-xs);
  font-weight: 500;
  padding: 0 var(--space-sm);
  border-radius: var(--radius-pill);
}
.live, .matched { background: var(--tint); color: var(--accent); }
.result {
  background: linear-gradient(112deg, var(--tint), var(--bg-card));
  border: 1px solid color-mix(in srgb, var(--color-primary) 20%, var(--border-color));
  border-radius: var(--radius-lg);
  padding: var(--space-md);
  color: var(--text-secondary);
}
.headline strong {
  display: block;
  color: var(--accent);
  font-size: calc(var(--font-xxl) + var(--space-sm));
  line-height: 1.3;
}
.headline small { font-size: var(--font-sm); font-weight: 500; }
.placement { gap: var(--space-xs); display: grid; grid-template-columns: auto 1fr; }
.placement svg { color: var(--accent); width: var(--font-lg); height: var(--font-lg); }
.placement b, .no-score b { font-size: var(--font-md); color: var(--text-primary); }
.placement span { grid-column: 1 / -1; text-align: end; font-size: var(--font-xs); }
.headline + .no-score { margin-top: var(--space-sm); }
dl, .months {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 10rem), 1fr));
  gap: var(--space-sm) var(--space-lg);
  margin-top: var(--space-12);
}
dl { border-top: 1px solid var(--border-color); padding-top: var(--space-12); }
dl div { display: flex; align-items: baseline; gap: var(--space-sm); }
@media (max-width: 480px) { dl div { justify-content: space-between; } }
dd, .months strong { color: var(--text-primary); font-weight: 600; }
.breakdown, .ranking, .rules { margin-top: var(--space-lg); }
.months { gap: var(--space-sm); }
.months a {
  display: grid;
  align-content: start;
  gap: var(--space-xs);
  border-radius: var(--radius-md);
  padding: var(--space-12);
  border: 1px solid var(--border-color);
}
.months a:hover { border-color: var(--color-primary); text-decoration: none; }
.months svg { font-size: var(--font-xs); }
.months strong { font-size: var(--font-lg); }
.months small, .ranking-heading span, .hint, .rules { font-size: var(--font-xs); color: var(--text-secondary); }
table { width: 100%; border-collapse: collapse; margin: var(--space-sm) 0; table-layout: fixed; }
th, td { text-align: right; padding: var(--space-sm); }
th:first-child { text-align: left; }
thead th { background: var(--bg-main); font-size: var(--font-xs); color: var(--text-secondary); font-weight: 500; }
tbody tr { border-bottom: 1px solid var(--border-color); }
td:last-child { font-weight: 600; }
.me { background: var(--bg-card); color: var(--accent); }
.notice { text-align: center; color: var(--text-secondary); padding: var(--space-lg) 0; }
.rules { padding-top: var(--space-12); border-top: 1px solid var(--border-color); }
.rules h3 { font-size: var(--font-sm); }
.rules p, .no-score p { margin-top: var(--space-xs); }
@media (max-width: 480px) {
  .result { padding: var(--space-12); }
  .seasons, th, td { padding-inline: var(--space-sm); }
  .switch a { padding: var(--space-sm); }
  .months a { grid-template-columns: 1fr auto; align-items: center; column-gap: var(--space-sm); }
  .months span { justify-content: start; }
  .months small { grid-column: 1 / -1; }
  .months strong { font-size: var(--font-md); }
  h2 { font-size: var(--font-md); }
}
</style>
