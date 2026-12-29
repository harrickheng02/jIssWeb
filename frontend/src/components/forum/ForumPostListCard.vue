<script setup lang="ts">
import ForumEngagementButtons from '@/components/forum/ForumEngagementButtons.vue'
import { ChatDotRound, View } from '@element-plus/icons-vue'
import ForumRepliesLockedMark from '@/components/forum/ForumRepliesLockedMark.vue'
import AuthorAiBadge from '@/components/forum/AuthorAiBadge.vue'
import ArenaAccuseButton from '@/components/forum/ArenaAccuseButton.vue'
import type { ForumPostListItem, ForumPostListPatch } from '@/api/clients'
import { isLocalPostId } from '@/utils/forumLocalContent'
import { canEngagePost } from '@/composables/useForumPostEngagement'
import { forumAuthorLabel, formatPublishedUtc } from '@/utils/forumPostDisplay'

const props = withDefaults(
  defineProps<{
    post: ForumPostListItem
    /** When set, tag chips reflect active filter (home feed). */
    tagFilterValue?: string | null
    /** Home: tags filter feed; personal lists: read-only tags. */
    tagClickable?: boolean
  }>(),
  {
    tagFilterValue: null,
    tagClickable: false,
  },
)

const emit = defineEmits<{
  titleClick: [id: string]
  tagClick: [tag: string]
  commentStatClick: [id: string]
  authorClick: [id: string]
  patchPost: [patch: ForumPostListPatch]
  favoriteRemoved: []
}>()

function onTitle() {
  emit('titleClick', props.post.id)
}

function onTag(tag: string) {
  if (!props.tagClickable) return
  emit('tagClick', tag)
}

function onCommentStat() {
  emit('commentStatClick', props.post.id)
}

function onAuthor() {
  emit('authorClick', props.post.authorId)
}
</script>

<template>
  <el-card class="post-card" shadow="hover">
    <div class="post-topline">
      <div class="post-topline-left">
        <el-tag size="small" effect="plain">{{ post.board }}</el-tag>
        <el-tag v-if="post.isSticky" size="small" type="warning" effect="plain">置顶</el-tag>
        <el-tag v-if="post.isFeatured" size="small" type="success" effect="plain" class="featured-mark">精华</el-tag>
        <el-tag v-if="isLocalPostId(post.id)" size="small" type="info">仅本机</el-tag>
        <el-tag v-else-if="post.pendingReview || post.state === 'pending_review'" size="small" type="warning" effect="plain" class="pending-mark">审核中</el-tag>
        <ForumRepliesLockedMark v-if="post.repliesLocked" :size="16" />
      </div>
      <time v-if="post.favoritedAtUtc" class="post-time" :datetime="post.favoritedAtUtc">
        收藏于 {{ formatPublishedUtc(post.favoritedAtUtc) }}
      </time>
      <time v-else class="post-time" :datetime="post.publishedAtUtc">{{ formatPublishedUtc(post.publishedAtUtc) }}</time>
    </div>

    <div
      class="post-title"
      role="link"
      tabindex="0"
      @click="onTitle"
      @keydown.enter.prevent="onTitle"
    >
      {{ post.title }}
    </div>

    <p class="post-excerpt">{{ post.excerpt }}</p>

    <div class="post-meta">
      <el-link v-if="tagClickable" class="post-author-link" underline="never" @click="onAuthor">
        {{ forumAuthorLabel(post.authorDisplayName, post.authorId) }}
      </el-link>
      <span v-else class="post-author-link">{{ forumAuthorLabel(post.authorDisplayName, post.authorId) }}</span>
      <AuthorAiBadge :author-id="post.authorId" inline />
      <ArenaAccuseButton v-if="canEngagePost(post)" :author-id="post.authorId" />
      <div class="tag-list">
        <el-tag
          v-for="tag in post.tags"
          :key="tag"
          size="small"
          :class="tagClickable ? 'clickable-tag' : 'tag-readonly'"
          :type="tagFilterValue === tag ? 'primary' : 'info'"
          @click.stop="onTag(tag)"
        >
          {{ tag }}
        </el-tag>
      </div>
    </div>

    <div class="post-stats">
      <ForumEngagementButtons
        :post="post"
        @patch-post="emit('patchPost', $event)"
        @favorite-removed="emit('favoriteRemoved')"
      />
      <button type="button" class="stat-chip" title="评论" @click="onCommentStat">
        <el-icon class="stat-ep" aria-hidden="true"><ChatDotRound /></el-icon>
        <span class="stat-num">{{ post.comments }}</span>
      </button>
      <span class="stat-views" title="浏览">
        <el-icon class="stat-ep stat-ep--muted" aria-hidden="true"><View /></el-icon>
        <span class="stat-num stat-num--muted">{{ post.views }}</span>
      </span>
    </div>
  </el-card>
</template>

<style scoped>
.post-card {
  border-radius: var(--radius-lg);
  min-width: 0;
}

.post-topline,
.post-meta,
.post-stats {
  display: flex;
  align-items: center;
}

.post-topline {
  flex-wrap: wrap;
  justify-content: space-between;
  gap: var(--space-12);
}

.post-topline-left {
  flex-wrap: wrap;
  max-width: 100%;
  display: inline-flex;
  align-items: center;
  gap: var(--space-sm);
  min-width: 0;
}

.post-time {
  color: var(--text-secondary);
  font-size: var(--font-xs);
  line-height: var(--line-height);
}

.post-title {
  overflow-wrap: anywhere;
  margin-top: var(--space-12);
  font-size: var(--font-lg);
  font-weight: 700;
  width: 100%;
  max-width: 100%;
  line-height: 1.4;
  display: -webkit-box;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
  overflow: hidden;
  color: var(--color-primary);
  cursor: pointer;
  outline: none;
}

.post-title:focus-visible {
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--color-primary) 35%, transparent);
  border-radius: var(--radius-sm);
}

.post-excerpt {
  margin: var(--space-12) 0 var(--space-md);
  color: var(--text-secondary);
  font-size: var(--font-sm);
  line-height: var(--line-height);
  display: -webkit-box;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
  overflow: hidden;
  word-break: break-word;
}

.post-meta {
  justify-content: space-between;
  gap: var(--space-12);
  flex-wrap: wrap;
}

.post-author-link {
  font-size: var(--font-sm);
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.tag-list {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
}

.clickable-tag {
  cursor: pointer;
}

.tag-readonly {
  cursor: default;
}

.post-stats {
  margin-top: var(--space-md);
  gap: var(--space-12);
  flex-wrap: wrap;
  align-items: center;
}

.stat-chip {
  display: inline-flex;
  align-items: center;
  gap: var(--space-xs);
  border: 0;
  background: transparent;
  color: var(--text-secondary);
  border-radius: var(--radius-pill);
  padding: var(--space-xs) var(--space-12);
  font-size: var(--font-xs);
  line-height: var(--line-height);
  cursor: pointer;
}

.stat-chip:hover:not(:disabled) {
  color: var(--color-primary);
}

.stat-ep {
  font-size: 18px;
  width: 18px;
  height: 18px;
  flex-shrink: 0;
}

.stat-ep--muted {
  color: var(--text-secondary);
}

.stat-num {
  font-variant-numeric: tabular-nums;
  min-width: 1ch;
}

.stat-num--muted {
  color: var(--text-secondary);
}

.featured-mark {
  flex-shrink: 0;
}

.stat-views {
  display: inline-flex;
  align-items: center;
  gap: var(--space-xs);
  padding: var(--space-xs) 0;
  color: var(--text-secondary);
}
</style>
