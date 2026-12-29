<script setup lang="ts">
import { formatPublishedUtc } from '@/utils/forumPostDisplay'
import { isLocalContentId } from '@/utils/forumLocalContent'
import { useMeReplies } from '@/composables/useMeReplies'
import MeContentList from './MeContentList.vue'

const { items, status, load } = useMeReplies()
</script>

<template>
  <MeContentList noun="回复" :status="status" @reload="load">
    <el-card v-for="r in items" :key="r.id" class="reply-card" shadow="hover">
      <div class="reply-meta">
        <el-tag v-if="isLocalContentId(r.id) || r.localOnly" size="small" type="info">仅本机</el-tag>
        <el-tag v-else-if="r.pendingReview || r.state === 'pending_review'" size="small" type="warning">审核中</el-tag>
        <time :datetime="r.createdAtUtc">{{ formatPublishedUtc(r.createdAtUtc) }}</time>
        <span v-if="r.updatedAtUtc">已编辑</span>
      </div>
      <p class="reply-body">{{ r.body }}</p>
      <span v-if="r.postAvailable === false" class="unavailable">原帖暂不可见</span>
      <RouterLink
        v-else
        class="reply-link"
        :to="{ name: 'post-detail', params: { id: r.postId }, query: { reply: r.id } }"
      >
        {{ r.postTitle || '查看原帖' }}
      </RouterLink>
    </el-card>
  </MeContentList>
</template>

<style scoped>
.reply-card {
  border-radius: var(--radius-lg);
  min-width: 0;
}

.reply-meta,
.unavailable {
  font-size: var(--font-xs);
  line-height: var(--line-height);
  color: var(--text-secondary);
}

.reply-meta {
  display: flex;
  align-items: center;
  gap: var(--space-sm);
  flex-wrap: wrap;
}

.reply-body,
.reply-link {
  display: -webkit-box;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
  overflow: hidden;
  overflow-wrap: anywhere;
  font-size: var(--font-sm);
  line-height: var(--line-height);
}

.reply-body {
  margin: var(--space-12) 0;
  color: var(--text-primary);
}

.reply-link {
  color: var(--color-primary-active);
  text-decoration: none;
}

.reply-link:hover {
  text-decoration: underline;
}
</style>
