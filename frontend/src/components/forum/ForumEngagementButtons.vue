<script setup lang="ts">
import { useRouter } from 'vue-router'
import { Star, StarFilled } from '@element-plus/icons-vue'
import type { ForumPostListItem, ForumPostListPatch } from '@/api/clients'
import IconThumbUp from '@/components/icons/IconThumbUp.vue'
import IconThumbUpOutline from '@/components/icons/IconThumbUpOutline.vue'
import { canEngagePost, useForumPostEngagement } from '@/composables/useForumPostEngagement'

const props = defineProps<{ post: ForumPostListItem; detail?: boolean }>()
const emit = defineEmits<{
  patchPost: [patch: ForumPostListPatch]
  favoriteRemoved: []
}>()
const router = useRouter()
const { liked, saved, busyLike, busyFavorite, toggleLike, toggleFavorite } = useForumPostEngagement(
  () => props.post,
  patch => emit('patchPost', patch),
  () => emit('favoriteRemoved'),
  () => void router.push({ name: 'auth' }),
)
</script>

<template>
  <template v-if="canEngagePost(post)">
    <button
      type="button"
      class="stat-chip"
      :aria-pressed="liked.active"
      :aria-label="liked.active ? '取消点赞' : '点赞'"
      :title="liked.active ? '取消点赞' : '点赞'"
      :disabled="busyLike"
      @click="toggleLike"
    >
      <IconThumbUp v-if="liked.active" class="stat-icon" aria-hidden="true" />
      <IconThumbUpOutline v-else class="stat-icon" aria-hidden="true" />
      <span v-if="detail">{{ liked.active ? '已赞' : '点赞' }}</span>
      <span class="stat-num">{{ liked.count }}</span>
    </button>
    <button
      type="button"
      class="stat-chip stat-chip--fav"
      :aria-pressed="saved.active"
      :aria-label="saved.active ? '取消收藏' : '收藏'"
      :title="saved.active ? '取消收藏' : '收藏'"
      :disabled="busyFavorite"
      @click="toggleFavorite"
    >
      <el-icon class="stat-icon" aria-hidden="true"><StarFilled v-if="saved.active" /><Star v-else /></el-icon>
      <span v-if="detail">{{ saved.active ? '已收藏' : '收藏' }}</span>
      <span class="stat-num">{{ saved.count }}</span>
    </button>
  </template>
</template>

<style scoped>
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

.stat-chip:hover:not(:disabled),
.stat-chip[aria-pressed="true"] {
  color: var(--color-primary-active);
}

.stat-chip:disabled {
  cursor: default;
  opacity: 0.7;
}

.stat-icon {
  font-size: var(--font-lg);
  width: var(--font-lg);
  height: var(--font-lg);
  flex-shrink: 0;
}

.stat-num {
  font-variant-numeric: tabular-nums;
  min-width: 1ch;
}
</style>
