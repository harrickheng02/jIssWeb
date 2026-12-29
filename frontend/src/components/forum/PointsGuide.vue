<script setup lang="ts">
import ArenaAccuseButton from '@/components/forum/ArenaAccuseButton.vue'

defineProps<{ authorId?: string }>()
</script>

<template>
  <div class="earn-hint">
    <span v-if="authorId">你可以免费匿名标记这位作者。</span>
    <span v-else>在论坛里选择「怀疑是 AI？」可匿名标记作者。</span>
    指认命中后会在揭露结算时获得积分，误判可能扣分。
    <ArenaAccuseButton v-if="authorId" :author-id="authorId" />
    <RouterLink v-else :to="{ name: 'home' }">去论坛</RouterLink>
  </div>
</template>

<style scoped>
.earn-hint {
  padding: var(--space-12) var(--space-md);
  background: var(--hover-bg);
  color: var(--text-secondary);
  font-size: var(--font-sm);
  line-height: var(--line-height);
  border-radius: var(--radius-md);
}
a, .earn-hint :deep(.arena-accuse-btn) {
  color: var(--color-primary);
  white-space: nowrap;
  font-size: inherit;
  text-decoration: none;
}
a:hover { text-decoration: underline; }
</style>
