<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { Refresh } from '@element-plus/icons-vue'
import type { InquiryScope, InquiryStatus } from '@/api/arena'
import { useInquiryInbox } from '@/composables/useInquiryInbox'

const route = useRoute()
const tabs: { key: InquiryScope; label: string }[] = [
  { key: 'active', label: '进行中' },
  { key: 'answered', label: '已回应' },
  { key: 'expired', label: '已到期' },
]
const active = computed(() => tabs.find(tab => tab.key === route.query.scope) ?? tabs[0])
const scope = computed(() => active.value.key)
const { visible, hasExpired, now, after, loading, failed, load } = useInquiryInbox(scope)
const statusLabel: Record<InquiryStatus, string> = {
  open: '待回应', reviewing: '回复待审', locked: '已锁定', answered: '已回应', expired: '已到期',
}
const time = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })

function remaining(deadline: string) {
  const ms = Date.parse(deadline) - now.value
  if (ms < 60_000) return '剩余不足 1 分钟'
  const minutes = Math.floor(ms / 60_000)
  const hours = Math.floor(minutes / 60)
  return '剩余 ' + (hours ? hours + ' 小时' : '') + (minutes % 60 ? (hours ? ' ' : '') + minutes % 60 + ' 分钟' : '')
}
</script>

<template>
  <section class="forum-card inbox" aria-labelledby="inbox-title">
    <header>
      <h1 id="inbox-title">收到的质询</h1>
      <el-button link type="primary" :icon="Refresh" :disabled="loading" @click="load()">刷新</el-button>
    </header>
    <p class="hint">问题公开后 24 小时内提交回复。回复通过审核后，按提交时间认定是否按时回应。</p>

    <nav aria-label="质询分类">
      <RouterLink
        v-for="tab in tabs" :key="tab.key" replace
        :to="{ name: 'me-inquiries', query: tab.key === 'active' ? {} : { scope: tab.key } }"
        :class="{ selected: scope === tab.key }" :aria-current="scope === tab.key ? 'page' : undefined"
      >{{ tab.label }}</RouterLink>
    </nav>

    <div :aria-busy="loading">
      <p v-if="hasExpired" class="changed" role="status">
        有质询已到期。
        <RouterLink :to="{ name: 'me-inquiries', query: { scope: 'expired' } }" replace>查看已到期的质询</RouterLink>
      </p>
      <ul v-if="visible.length">
        <li v-for="row in visible" :key="row.postId">
          <div class="content">
            <div class="meta">
              <span class="status" :class="row.status">
                {{ scope === 'expired' && row.status === 'reviewing' ? '按时提交，回复待审' : statusLabel[row.status] }}
              </span>
              <span v-if="row.status === 'open'" class="remaining">{{ remaining(row.respondByUtc) }}</span>
            </div>
            <p class="question">{{ row.question }}</p>
            <p class="deadline">截止时间 <time :datetime="row.respondByUtc">{{ time.format(new Date(row.respondByUtc)) }}</time></p>
          </div>
          <RouterLink
            class="action" :class="{ primary: row.status === 'open' }"
            :to="{ name: 'post-detail', params: { id: row.postId }, hash: row.status === 'open' ? '#reply' : '' }"
          >{{ row.status === 'open' ? '去回复' : '查看原帖' }}</RouterLink>
        </li>
      </ul>
      <p v-if="loading" class="state" role="status">正在读取质询…</p>
      <div v-else-if="failed" class="state" role="alert">
        暂时无法读取质询。
        <el-button link type="primary" @click="load(failed === 'more')">重试</el-button>
      </div>
      <div v-else-if="after" class="state">
        <el-button plain @click="load(true)">加载更多</el-button>
      </div>
      <p v-else-if="!visible.length" class="state">暂无{{ active.label }}的质询</p>
    </div>
  </section>
</template>

<style scoped>
.inbox { color: var(--text-secondary); font-size: var(--font-sm); line-height: var(--line-height); }
h1, ul, p { margin: 0; }
h1 { font-size: var(--font-xl); font-weight: 600; color: var(--text-primary); }
header, nav, li, .meta { display: flex; align-items: center; flex-wrap: wrap; gap: var(--space-sm); }
header, li { justify-content: space-between; }
.hint { margin: var(--space-sm) 0; }
a { color: var(--color-primary); text-decoration: none; }
nav { gap: var(--space-lg); border-bottom: 1px solid var(--border-color); }
nav a { padding: var(--space-12) 0; color: var(--text-secondary); border-bottom: 2px solid transparent; }
nav a:hover, nav .selected { color: var(--color-primary); }
nav .selected { border-color: currentColor; font-weight: 600; }
ul { padding: 0; list-style: none; }
li { gap: var(--space-md); padding: var(--space-md) 0; }
li + li { border-top: 1px solid var(--border-color); }
.content { min-width: 0; flex: 1 1 240px; }
.meta, .deadline, .changed { font-size: var(--font-xs); }
.status { padding: var(--space-xs) var(--space-sm); border-radius: var(--radius-pill); background: var(--hover-bg); }
.open, .remaining { color: var(--color-primary); }
.open { background: color-mix(in srgb, var(--color-primary) 10%, transparent); }
.question { color: var(--text-primary); font-size: var(--font-md); margin: var(--space-sm) 0; overflow-wrap: anywhere; }
.action { margin-left: auto; padding: var(--space-sm) var(--space-12); border-radius: var(--radius-md); }
.action:hover { background: var(--hover-bg); }
.action.primary { background: var(--color-primary); color: var(--el-color-white); }
.action.primary:hover { background: var(--color-primary-active); }
.changed { padding-top: var(--space-12); }
.state { padding: var(--space-lg) 0; text-align: center; }
</style>
