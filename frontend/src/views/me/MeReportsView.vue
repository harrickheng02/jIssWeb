<script setup lang="ts">
import { computed } from 'vue'
import { Refresh } from '@element-plus/icons-vue'
import type { MyReportFilter, MyReportItem, MyReportStatus } from '@/api/clients'
import { useMyForumReports } from '@/composables/useMyForumReports'
import { isLocalContentId } from '@/utils/forumLocalContent'
import { isReportId, myReportsRoute } from '@/utils/forumReportLinks'

const { query, result, detail, totalPages, loading, error, load } = useMyForumReports()
const filters: { key: MyReportFilter; label: string }[] = [
  { key: 'all', label: '全部' }, { key: 'pending', label: '待受理' },
  { key: 'processing', label: '处理中' }, { key: 'closed', label: '已结案' },
]
const labels: Record<MyReportStatus, string> = {
  pending: '待受理', processing: '处理中', resolved: '已处理', rejected: '已驳回',
}
const active = computed(() => filters.find(f => f.key === query.value?.status))
const time = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })

function target(row: MyReportItem) {
  const { postId, replyId, targetType } = row
  if (!isReportId(postId) || isLocalContentId(postId)) return
  if (targetType === 'reply' && (!isReportId(replyId) || isLocalContentId(replyId))) return
  return { name: 'post-detail', params: { id: postId }, query: targetType === 'reply' ? { reply: replyId } : {} }
}
function title(row: MyReportItem) {
  if (!target(row)) return row.targetType === 'post' ? '举报的帖子暂不可查看' : '举报的回复暂不可查看'
  return typeof row.postTitle === 'string' && row.postTitle.trim() ? row.postTitle : '无标题帖子'
}

const original = computed(() => detail.value && target(detail.value))
const events = computed(() => {
  const row = detail.value
  if (!row) return []
  const nodes: { label: string; at?: string }[] = [{ label: '已提交', at: row.createdAtUtc }]
  if (row.acknowledgedAtUtc) nodes.push({ label: '已受理', at: row.acknowledgedAtUtc })
  if (row.status === 'resolved' || row.status === 'rejected')
    nodes.push({ label: labels[row.status], at: row.handledAtUtc })
  return nodes
})
</script>

<template>
  <section class="forum-card reports" aria-labelledby="reports-title" :aria-busy="loading">
    <RouterLink
      v-if="!query || query.report" class="back" replace
      :to="myReportsRoute(query?.status, query?.page)"
    >返回举报列表</RouterLink>
    <header>
      <h1 id="reports-title">{{ query?.report ? '举报进度' : '我的举报' }}</h1>
      <el-button v-if="query && !error" link type="primary" :icon="Refresh" :disabled="loading" @click="load">
        刷新
      </el-button>
    </header>
    <template v-if="query && !query.report">
      <p class="hint">仅展示你提交的举报，已结案记录会在保留期满后清理。</p>
      <nav class="filters" aria-label="举报状态">
        <RouterLink
          v-for="filter in filters" :key="filter.key" replace
          :to="myReportsRoute(filter.key)" :aria-label="filter.label"
          :aria-current-value="query.status === filter.key ? 'page' : 'false'"
          :aria-describedby="result ? 'count-' + filter.key : undefined"
          :class="{ selected: query.status === filter.key }"
        >
          {{ filter.label }}
          <span :id="'count-' + filter.key" class="count">{{ result?.counts[filter.key] ?? '–' }}</span>
        </RouterLink>
      </nav>
    </template>

    <p v-if="!query" class="state" role="alert">举报地址无效，请返回列表重新选择。</p>
    <p v-else-if="loading" class="state" role="status">正在加载举报记录…</p>
    <p v-else-if="error === 'unavailable'" class="state" role="status">举报记录不可用，可能已超过保留期限。</p>
    <div v-else-if="error" class="state" role="alert">
      暂时无法加载举报记录。
      <el-button type="primary" link @click="load">重试</el-button>
    </div>
    <article v-else-if="detail">
      <div class="meta">
        <span class="status" :class="detail.status">{{ labels[detail.status] }}</span>
        <span>{{ detail.targetType === 'reply' ? '回复举报' : '帖子举报' }}</span>
      </div>
      <h2>{{ title(detail) }}</h2>
      <RouterLink v-if="original" class="original" :to="original">
        {{ detail.targetType === 'reply' ? '查看原回复' : '查看原帖' }}
      </RouterLink>
      <h3>我的说明</h3>
      <p class="reason">{{ detail.reason?.trim() || '未填写说明' }}</p>
      <h3>处理记录</h3>
      <ol>
        <li v-for="event in events" :key="event.label">
          <strong>{{ event.label }}</strong>
          <time v-if="event.at" :datetime="event.at">{{ time.format(new Date(event.at)) }}</time>
        </li>
      </ol>
      <p class="reference">举报编号 {{ detail.id }}</p>
    </article>
    <template v-else-if="result">
      <p v-if="!result.counts.all" class="state">还没有举报记录</p>
      <p v-else-if="!result.items.length" class="state">暂无{{ active?.label }}的举报</p>
      <ul v-else>
        <li v-for="row in result.items" :key="row.id">
          <RouterLink class="entry" :to="myReportsRoute(query.status, query.page, row.id)">
            <div class="meta">
              <span class="status" :class="row.status">{{ labels[row.status] }}</span>
              <span>{{ row.targetType === 'reply' ? '回复举报' : '帖子举报' }}</span>
            </div>
            <h2>{{ title(row) }}</h2>
            <div class="foot">
              <time :datetime="row.createdAtUtc">{{ time.format(new Date(row.createdAtUtc)) }} 提交</time>
              <span>查看进度</span>
            </div>
          </RouterLink>
        </li>
      </ul>
      <nav v-if="totalPages > 1" class="pager" aria-label="举报分页">
        <RouterLink v-if="query.page > 1" :to="myReportsRoute(query.status, query.page - 1)">上一页</RouterLink>
        <span>第 {{ query.page }} / {{ totalPages }} 页</span>
        <RouterLink v-if="query.page < totalPages" :to="myReportsRoute(query.status, query.page + 1)">下一页</RouterLink>
      </nav>
    </template>
  </section>
</template>

<style scoped>
.reports {
  --accent: color-mix(in srgb, var(--color-primary) 65%, var(--text-primary));
  font-size: var(--font-sm);
  color: var(--text-secondary);
  line-height: var(--line-height);
  overflow-wrap: anywhere;
}
h1, h2, h3, p, ul, ol { margin: 0; }
h1, h2, h3, strong { color: var(--text-primary); font-weight: 600; }
h1 { font-size: var(--font-xl); }
h2 { font-size: var(--font-md); margin: var(--space-sm) 0; }
h3 { margin: var(--space-lg) 0 var(--space-sm); font-size: var(--font-sm); }
header, .meta, .foot, .pager, ol li { display: flex; align-items: center; flex-wrap: wrap; gap: var(--space-sm); }
header, .foot { justify-content: space-between; }
.hint { margin: var(--space-xs) 0 var(--space-md); }
a { color: var(--accent); text-decoration: none; }
.back, .original, .pager a { display: inline-flex; align-items: center; min-height: 2.75rem; }
.back:hover, .original:hover, .pager a:hover { text-decoration: underline; }
a:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
.filters { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: var(--space-sm); }
.filters a {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  align-items: center;
  min-height: 2.75rem;
  gap: var(--space-xs);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-md);
  color: var(--text-secondary);
}
.filters a:hover { background: var(--hover-bg); }
.filters .selected {
  border-color: currentColor;
  background: color-mix(in srgb, var(--accent) 6%, var(--bg-card));
  color: var(--accent);
  font-weight: 600;
}
.count { font-variant-numeric: tabular-nums; }
ul, ol { padding: 0; list-style: none; }
ul li + li, .pager, .reference { border-top: 1px solid var(--border-color); }
article, .entry { display: block; padding: var(--space-md) 0; }
.entry:hover h2 { color: var(--accent); }
.meta, time, .reference { color: var(--text-secondary); font-size: var(--font-xs); }
.status { font-weight: 600; background: var(--hover-bg); padding: var(--space-xs) var(--space-sm); border-radius: var(--radius-sm); }
.pending { color: color-mix(in srgb, var(--el-color-warning) 44%, var(--text-primary)); }
.processing { color: var(--accent); }
.resolved { color: color-mix(in srgb, var(--el-color-success) 48%, var(--text-primary)); }
.reason {
  white-space: pre-wrap;
  color: var(--text-primary);
  padding: var(--space-12);
  background: var(--bg-main);
  border-radius: var(--radius-sm);
}
ol li { position: relative; padding-left: var(--space-lg); }
ol li:not(:last-child) { padding-bottom: var(--space-md); }
ol li::before, ol li:not(:last-child)::after { content: ''; position: absolute; left: var(--space-xs); top: 0.75em; }
ol li::before { width: var(--space-sm); height: var(--space-sm); border-radius: 50%; background: var(--color-primary); transform: translate(-50%, -50%); }
ol li:not(:last-child)::after { width: 1px; background: var(--border-color); top: calc(0.75em + var(--space-xs)); height: calc(100% - var(--space-sm)); }
.reference { margin-top: var(--space-lg); padding-top: var(--space-12); }
.state { text-align: center; padding: var(--space-xl) 0; }
.pager { justify-content: center; gap: var(--space-md); }
@media (max-width: 560px) {
  .filters { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .pager { gap: var(--space-sm); }
}
</style>
