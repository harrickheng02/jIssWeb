<script setup lang="ts">
import { RouterLink } from 'vue-router'
import { Refresh } from '@element-plus/icons-vue'
import { reminderFeedback, reminderKinds, reminderReasons, reminderStatuses } from '@/constants/discussionReminders'
import { filterLabels, filters, useReminderQueue } from '@/composables/useReminderQueue'

const {
  filter, page, rows, loading, error, receipt, failed, busy, total, pages, select, load, decide,
} = useReminderQueue()
const date = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })

function timestamp(value: string) {
  const t = Date.parse(value)
  return Number.isFinite(t) ? date.format(t) : '时间未知'
}
</script>

<template>
  <section class="reminders" aria-labelledby="reminders-title">
    <header class="queue-header">
      <h2 id="reminders-title">交流提醒</h2>
      <el-button v-if="filter" :icon="Refresh" type="primary" link :disabled="loading" @click="load()">刷新</el-button>
    </header>
    <p class="hint">提醒私下发送给作者，不计入账号处罚。维持或撤销后，作者会收到处理结果。</p>
    <nav class="filters" aria-label="提醒状态">
      <button
        v-for="value in filters" :key="value" type="button"
        :aria-pressed="filter === value" @click="select(value)"
      >{{ filterLabels[value] }}</button>
    </nav>
    <p v-if="receipt" class="receipt" role="status">{{ receipt }}</p>
    <div v-if="!filter" class="empty" role="alert">提醒状态无效，请重新选择。</div>
    <div v-else-if="error" class="empty" role="alert">
      {{ error }} <el-button type="primary" link @click="load()">重试</el-button>
    </div>
    <el-skeleton v-else-if="loading" :rows="6" animated />
    <p v-else-if="!rows.length" class="empty" role="status">
      {{ filter === 'all' ? '暂无交流提醒' : '暂无' + filterLabels[filter] + '的提醒' }}
    </p>
    <template v-else>
      <p class="count" aria-live="polite">共 {{ total }} 条</p>
      <article v-for="row in rows" :key="row.id" class="review" :aria-busy="busy.has(row.id)">
        <header class="review__summary">
          <span class="status" :class="{ pending: row.status === 'requested' }">{{ reminderStatuses[row.status] }}</span>
          <strong>{{ reminderKinds[row.kind] }}</strong>
          <span>{{ row.board }} · {{ row.targetType === 'reply' ? '回复' : '帖子' }}</span>
          <span>置信度 {{ Math.round(row.confidence * 100) }}%</span>
          <time :datetime="row.createdAtUtc">{{ timestamp(row.createdAtUtc) }} 发出</time>
        </header>

        <div v-if="row.contentState === 'current' && row.postId" class="original">
          <h3><RouterLink :to="{
            name: 'post-detail', params: { id: row.postId }, query: row.replyId ? { reply: row.replyId } : undefined,
          }">{{ row.title || '查看原帖' }}</RouterLink></h3>
          <p v-if="row.body.length <= 200" class="body">{{ row.body }}</p>
          <details v-else>
            <summary>展开完整{{ row.targetType === 'reply' ? '回复' : '正文' }}（{{ row.body.length }} 字）</summary>
            <p class="body">{{ row.body }}</p>
          </details>
        </div>
        <p v-else class="original hint">
          {{ row.contentState === 'changed' ? '原文已修改' : '原文暂不可查看' }}，无法核对提醒发出时的内容。
        </p>

        <div class="review__bottom">
          <div class="reactions">
            <p v-if="row.reviewReason">
              复核理由 · <strong>{{ reminderReasons[row.reviewReason] }}</strong>
              <time v-if="row.requestedAtUtc" :datetime="row.requestedAtUtc">{{ timestamp(row.requestedAtUtc) }} 申请</time>
            </p>
            <p v-if="row.feedback">作者反馈 · {{ reminderFeedback[row.feedback] }}</p>
            <p v-if="!row.reviewReason && !row.feedback" class="hint">作者暂未反馈</p>
            <time v-if="row.decidedAtUtc" :datetime="row.decidedAtUtc">{{ timestamp(row.decidedAtUtc) }} 处理</time>
          </div>
          <div v-if="row.status !== 'withdrawn'" class="actions">
            <el-button
              type="primary" plain :disabled="busy.has(row.id)" @click="decide(row, 'withdraw')"
            >撤销提醒</el-button>
            <el-button
              v-if="row.status === 'requested' && row.contentState === 'current' && row.postId"
              type="primary" :disabled="busy.has(row.id)" @click="decide(row, 'uphold')"
            >维持提醒</el-button>
          </div>
        </div>
        <p v-if="failed.has(row.id)" role="alert" class="hint">暂时无法确认处理结果，请刷新核对或重试。</p>
      </article>
      <div v-if="pages > 1" class="pager">
        <el-button :disabled="page <= 1" @click="select(filter, page - 1)">上一页</el-button>
        <span>第 {{ page }} / {{ pages }} 页</span>
        <el-button :disabled="page >= pages" @click="select(filter, page + 1)">下一页</el-button>
      </div>
    </template>
  </section>
</template>

<style scoped>
.reminders { font-size: var(--font-sm); line-height: var(--line-height); overflow-wrap: anywhere; }
h2, h3, p { margin: 0; }
h2 { font-size: var(--font-lg); }
h3 { font-size: var(--font-md); }
h3 a {
  color: var(--text-primary);
  text-decoration: none;
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}
h3 a:hover, summary, .receipt { color: var(--color-primary); }
summary { cursor: pointer; margin-top: var(--space-xs); }
.queue-header, .filters, .review__summary, .review__bottom, .actions, .pager {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm) var(--space-12);
}
.queue-header, .review__bottom { justify-content: space-between; }
.hint, .review__summary, time, .count { color: var(--text-secondary); }
.hint, .body { margin-top: var(--space-xs); }
.filters { margin: var(--space-md) 0; gap: var(--space-xs); }
.filters button {
  padding: var(--space-sm) var(--space-12);
  border: 1px solid transparent;
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--text-secondary);
  font: inherit;
  cursor: pointer;
}
.filters button:hover { background: var(--bg-card); }
.filters [aria-pressed="true"], .status.pending {
  background: var(--el-color-primary-light-9);
  color: var(--color-primary);
  font-weight: 600;
}
.filters [aria-pressed="true"] { border-color: var(--el-color-primary-light-7); }
.receipt, .count { margin-bottom: var(--space-sm); }
.review, .empty {
  border-radius: var(--radius-lg);
  border: 1px solid var(--border-color);
  padding: var(--space-md);
  background: var(--bg-card);
}
.empty { text-align: center; padding: var(--space-xl) var(--space-md); }
.review { margin-bottom: var(--space-12); }
.review__summary strong { color: var(--text-primary); }
.review__summary time { margin-left: auto; }
.status { padding: var(--space-xs) var(--space-sm); background: var(--hover-bg); border-radius: var(--radius-sm); }
.original { background: var(--bg-main); border-radius: var(--radius-md); margin: var(--space-12) 0; padding: var(--space-12); }
.body { white-space: pre-wrap; }
.reactions { display: grid; gap: var(--space-xs); }
time { display: inline-block; font-size: var(--font-xs); }
.reactions p time { margin-left: var(--space-sm); }
.actions > * { margin: 0; }
.pager { justify-content: center; margin-top: var(--space-lg); }
@media (max-width: 600px) {
  .review { padding: var(--space-12); }
  .review__summary time { width: 100%; }
  .filters button { padding: var(--space-sm); min-height: 2.75rem; }
  .actions { width: 100%; }
  .actions > * { flex: 1; min-height: 2.75rem; }
}
</style>
