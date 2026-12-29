<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import { Refresh } from '@element-plus/icons-vue'
import type { ForumNotificationItem } from '@/api/clients'
import DiscussionReminderActions from '@/components/forum/DiscussionReminderActions.vue'
import { notificationTabs, useNotificationCenter } from '@/composables/useNotificationCenter'
import { isReportId, myReportsRoute } from '@/utils/forumReportLinks'
import { formatBadgeCount } from '@/utils/formatBadgeCount'

const router = useRouter()
const {
  active, unreadOnly, page, totalPages, items, counts, pending, canMarkGroup,
  react, reminderMessage, failedReminders,
  loading, loadFailed, writeFailed, location, setUnreadOnly, load, markRead,
} = useNotificationCenter()
const rows = computed(() => items.value.map(item => ({
  item,
  to: destination(item),
  progress: isReport(item) && isReportId(item.reportId) ? myReportsRoute('all', 1, item.reportId) : undefined,
})))
const bulkLabel = computed(() => !active.value || active.value.key === 'all' ? '全部已读' : active.value.label + '全部已读')
const date = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })

function timestamp(value: string) {
  const time = Date.parse(value)
  return Number.isFinite(time) ? date.format(time) : ''
}

function isReport(n: ForumNotificationItem) {
  return n.type === 'ReportResolved' || n.type === 'ReportAcknowledged'
}

function destination(n: ForumNotificationItem) {
  if (n.linkState === 'unavailable' || !n.postId?.trim() || n.type === 'ForumWarning') return
  if (isReport(n) && !n.postTitle?.trim()) return
  const query = n.replyId && n.linkState !== 'postOnly' ? { reply: n.replyId } : undefined
  return { name: 'post-detail', params: { id: n.postId }, query }
}

function description(n: ForumNotificationItem) {
  const title = n.postTitle || '内容已移除'
  switch (n.type) {
    case 'ReportResolved': return '系统：您对《' + title + '》的举报已处理'
    case 'ReportAcknowledged': return '系统：您对《' + title + '》的举报已受理，正在处理'
    case 'DiscussionReminder':
    case 'DiscussionReminderResult': {
      const subject = n.type === 'DiscussionReminder' ? '交流提醒' : '交流提醒处理结果'
      if (!n.postTitle) return subject
      return subject + ' · ' + (n.replyId ? '你在《' + n.postTitle + '》中的回复' : '你的帖子《' + n.postTitle + '》')
    }
    case 'ForumWarning': return '系统：您有一条社区违规警告，请遵守社区规范'
    case 'ArenaInquiry': return (n.actorDisplayName?.trim() || '社区成员') + ' 向你发起了公开质询'
    case 'ArenaRevealHit': return '你在本轮指认中命中' + (n.pointsAwarded ? '，获得 ' + n.pointsAwarded + ' 积分' : '')
    case 'ReplyToPost': return (n.actorDisplayName?.trim() || '社区成员') + ' 回复了你的帖子「' + title + '」'
    default: return '系统通知'
  }
}

function goPage(position: number) {
  if (active.value) void router.replace(location(active.value.key, position))
}
</script>

<template>
  <section class="notifications-page" aria-labelledby="notifications-title">
    <header class="notifications-head">
      <h1 id="notifications-title">通知</h1>
      <div class="head-actions">
        <RouterLink class="inbox-link" :to="{ name: 'me-inquiries' }">收到的质询</RouterLink>
        <el-button v-if="active" type="primary" link :icon="Refresh" :disabled="loading" @click="load()">刷新</el-button>
      </div>
    </header>

    <nav class="categories" aria-label="通知分类">
      <RouterLink
        v-for="tab in notificationTabs" :key="tab.key"
        replace :to="location(tab.key)" :class="{ selected: active?.key === tab.key }"
        :aria-current="active?.key === tab.key ? 'page' : undefined"
      >
        {{ tab.label }}
        <span v-if="counts?.[tab.key]" class="count" :aria-label="counts[tab.key] + ' 条未读'">
          {{ formatBadgeCount(counts[tab.key]) }}
        </span>
      </RouterLink>
    </nav>

    <div v-if="active" class="notifications-actions">
      <el-switch
        :model-value="unreadOnly" active-text="只看未读" aria-label="只看未读"
        @change="setUnreadOnly" @keydown.space.prevent="!$event.repeat && setUnreadOnly(!unreadOnly)"
      />
      <el-button
        type="primary" plain :disabled="!canMarkGroup" :loading="pending.has('group')" @click="markRead()"
      >{{ bulkLabel }}</el-button>
    </div>

    <p v-if="reminderMessage" class="receipt" role="status">{{ reminderMessage }}</p>
    <div v-if="writeFailed" class="notice-error" role="alert">未能更新已读状态，请重试。</div>
    <p v-if="!active" class="notice-error" role="alert">通知分类无效，请重新选择。</p>
    <div v-else-if="loadFailed" class="notice-error" role="alert">
      暂时无法读取通知。
      <el-button type="primary" link @click="load()">重试</el-button>
    </div>
    <div v-else :aria-busy="loading">
      <el-skeleton v-if="loading && !rows.length" :rows="6" animated />
      <p v-else-if="!rows.length" class="empty" role="status">
        暂无{{ unreadOnly ? '未读' : '' }}{{ active.key === 'all' ? '' : active.label }}通知
      </p>
      <ul v-else class="notifications-list">
        <li v-for="{ item, to, progress } in rows" :key="item.id" class="notification-card" :class="{ 'is-unread': !item.read, 'has-reminder': item.reminder }">
          <component
            :is="to ? RouterLink : item.read ? 'div' : 'button'" :to="to"
            class="notification-main" :class="{ actionable: to || !item.read }"
            @click="markRead(item)" @auxclick.middle="to && markRead(item)"
          >
            <span v-if="!item.read" class="dot" aria-label="未读" />
            <span class="notification-text">{{ description(item) }}</span>
            <span v-if="item.linkState === 'postOnly'" class="link-hint">原回复已不可查看，查看原帖</span>
            <span v-else-if="item.reminder?.contentState === 'changed'" class="link-hint">原文已修改</span>
            <span v-else-if="item.reminder?.contentState === 'unavailable'" class="link-hint">原文暂不可查看</span>
            <span v-else-if="item.linkState === 'unavailable'" class="link-hint">原帖暂不可查看</span>
            <time :datetime="item.createdAtUtc">{{ timestamp(item.createdAtUtc) }}</time>
          </component>
          <RouterLink
            v-if="progress" class="report-progress" :to="progress"
            @click="markRead(item)" @auxclick.middle="markRead(item)"
          >查看举报进度</RouterLink>
          <el-button
            v-if="!item.read" link type="primary" :loading="pending.has('item-' + item.id)"
            :disabled="loading || pending.has('group') || pending.has('reminder-' + item.id)" @click="markRead(item)"
          >标为已读</el-button>
          <DiscussionReminderActions
            v-if="item.reminder && (item.type === 'DiscussionReminder' || item.type === 'DiscussionReminderResult')"
            :id="item.id" :reminder="item.reminder" :result="item.type === 'DiscussionReminderResult'"
            :busy="loading || pending.has('group') || pending.has('item-' + item.id) || pending.has('reminder-' + item.id)"
            :failed="failedReminders.has(item.id)" @react="react(item, $event)"
          />
        </li>
      </ul>
      <div v-if="totalPages > 1" class="pager">
        <el-button :disabled="loading || page <= 1" @click="goPage(page - 1)">上一页</el-button>
        <span aria-live="polite">第 {{ page }} / {{ totalPages }} 页</span>
        <el-button :disabled="loading || page >= totalPages" @click="goPage(page + 1)">下一页</el-button>
      </div>
    </div>
  </section>
</template>

<style scoped>
.notifications-page {
  max-width: var(--container-max);
  margin: 0 auto;
  padding: var(--space-lg) var(--space-md);
  font-size: var(--font-sm);
  color: var(--text-primary);
  line-height: var(--line-height);
}
h1, p, ul { margin: 0; }
h1 { font-size: var(--font-xl); font-weight: 600; }
a { text-decoration: none; }
.notifications-head, .notifications-actions, .head-actions, .categories, .pager {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: var(--space-md);
}
.notifications-head, .notifications-actions { justify-content: space-between; }
.head-actions { margin-left: auto; }
.inbox-link, .categories a:hover, .categories .selected { color: var(--color-primary); }
.inbox-link:hover { text-decoration: underline; }
.categories {
  gap: var(--space-xs) var(--space-lg);
  margin-top: var(--space-md);
  border-bottom: 1px solid var(--border-color);
}
.categories a {
  display: inline-flex;
  align-items: center;
  gap: var(--space-xs);
  padding: var(--space-12) 0;
  border-bottom: 2px solid transparent;
  color: var(--text-secondary);
}
.categories .selected { border-color: currentColor; font-weight: 600; }
.count {
  border-radius: var(--radius-pill);
  padding: 0 var(--space-sm);
  font-size: var(--font-xs);
  background: var(--hover-bg);
}
.selected .count { background: color-mix(in srgb, var(--color-primary) 12%, transparent); }
.notifications-actions { margin: var(--space-md) 0; }
.receipt { color: var(--text-secondary); margin-bottom: var(--space-12); }
.has-reminder { flex-wrap: wrap; }
.has-reminder .notification-text {
  font-weight: 600;
  display: -webkit-box;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
  overflow: hidden;
}
.notice-error, .empty {
  border: 1px solid var(--border-color);
  background: var(--bg-card);
  border-radius: var(--radius-md);
  padding: var(--space-lg);
  text-align: center;
  color: var(--text-secondary);
}
.notice-error { margin: var(--space-md) 0; padding: var(--space-md); }
.notifications-list { list-style: none; padding: 0; display: grid; gap: var(--space-sm); }
.notification-card {
  position: relative;
  display: flex;
  align-items: center;
  gap: var(--space-sm);
  border-radius: var(--radius-md);
  border: 1px solid var(--border-color);
  background: var(--bg-card);
  padding: var(--space-md);
}
.report-progress { display: inline-flex; align-items: center; min-height: 2.75rem; color: var(--color-primary); }
.report-progress:hover { text-decoration: underline; }
.notification-card.is-unread { border-color: color-mix(in srgb, var(--color-primary) 35%, var(--border-color)); }
.notification-main {
  min-width: 0;
  flex: 1;
  display: grid;
  grid-template-columns: var(--space-sm) minmax(0, 1fr);
  gap: var(--space-xs) var(--space-sm);
  border: none;
  padding: 0;
  color: inherit;
  background: transparent;
  font: inherit;
  text-align: left;
}
.actionable { cursor: pointer; }
.actionable:hover .notification-text { color: var(--color-primary); }
.dot {
  margin-top: var(--space-sm);
  width: var(--space-sm);
  height: var(--space-sm);
  border-radius: 50%;
  background: var(--color-primary);
}
.notification-text, .link-hint, time { grid-column: 2; }
.notification-text { overflow-wrap: anywhere; }
.link-hint, time { color: var(--text-secondary); font-size: var(--font-xs); }
.pager { justify-content: center; margin-top: var(--space-lg); }
@media (max-width: 480px) {
  .categories { column-gap: var(--space-md); }
  .notification-card { padding: var(--space-12); flex-wrap: wrap; }
  .notification-card:has(.report-progress) .notification-main { flex-basis: 100%; }
  .report-progress { margin: 0 auto 0 var(--space-md); }
  .notifications-page { padding: var(--space-md) var(--space-12); }
}
</style>
