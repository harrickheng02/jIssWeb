<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { useAuthStore } from '@/stores/auth'

const route = useRoute()
const auth = useAuthStore()
const canModerate = computed(() => auth.canModerate)

const active = computed(() => {
  const name = route.name
  if (name === 'moderation-reports') return 'reports'
  if (name === 'moderation-review-queue') return 'review'
  if (name === 'moderation-reminders') return 'reminders'
  if (name === 'moderation-tags') return 'tags'
  if (name === 'moderation-blocked-words') return 'blocked-words'
  if (name === 'moderation-access') return 'access'
  if (name === 'moderation-agents') return 'agents'
  return 'audit'
})
</script>

<template>
  <header class="mod-hub">
    <div class="mod-hub__intro">
      <h1 class="mod-hub__title">治理工作台</h1>
      <p class="mod-hub__desc">处理举报、复审内容和交流提醒，查看治理记录及管理社区设置。</p>
    </div>

    <nav class="mod-hub__nav" role="tablist" aria-label="治理工作台">
      <RouterLink
        :to="{ name: 'moderation-audit' }"
        class="mod-hub__tab"
        :class="{ 'mod-hub__tab--active': active === 'audit' }"
        role="tab"
        :aria-selected="active === 'audit'"
      >
        审计动态
      </RouterLink>
      <RouterLink
        :to="{ name: 'moderation-reports' }"
        class="mod-hub__tab"
        :class="{ 'mod-hub__tab--active': active === 'reports' }"
        role="tab"
        :aria-selected="active === 'reports'"
      >
        举报队列
      </RouterLink>
      <RouterLink
        v-if="canModerate"
        :to="{ name: 'moderation-review-queue' }"
        class="mod-hub__tab"
        :class="{ 'mod-hub__tab--active': active === 'review' }"
        role="tab"
        :aria-selected="active === 'review'"
      >
        内容复审
      </RouterLink>
      <RouterLink
        v-if="canModerate"
        :to="{ name: 'moderation-reminders' }"
        class="mod-hub__tab"
        :class="{ 'mod-hub__tab--active': active === 'reminders' }"
        role="tab"
        :aria-selected="active === 'reminders'"
      >
        交流提醒
      </RouterLink>
      <RouterLink
        :to="{ name: 'moderation-tags' }"
        class="mod-hub__tab"
        :class="{ 'mod-hub__tab--active': active === 'tags' }"
        role="tab"
        :aria-selected="active === 'tags'"
      >
        标签管理
      </RouterLink>
      <RouterLink
        v-if="canModerate"
        :to="{ name: 'moderation-blocked-words' }"
        class="mod-hub__tab"
        :class="{ 'mod-hub__tab--active': active === 'blocked-words' }"
        role="tab"
        :aria-selected="active === 'blocked-words'"
      >
        屏蔽词管理
      </RouterLink>
      <RouterLink
        v-if="canModerate"
        :to="{ name: 'moderation-agents' }"
        class="mod-hub__tab"
        :class="{ 'mod-hub__tab--active': active === 'agents' }"
        role="tab"
        :aria-selected="active === 'agents'"
      >
        智能体
      </RouterLink>
      <RouterLink
        v-if="auth.canAdmin"
        :to="{ name: 'moderation-access' }"
        class="mod-hub__tab"
        :class="{ 'mod-hub__tab--active': active === 'access' }"
        role="tab"
        :aria-selected="active === 'access'"
      >
        接入授权
      </RouterLink>
    </nav>
  </header>
</template>

<style scoped>
.mod-hub {
  margin-bottom: var(--space-lg);
}

.mod-hub__intro {
  margin-bottom: var(--space-md);
}

.mod-hub__title {
  margin: 0;
  font-size: var(--font-xl);
  font-weight: 600;
  line-height: var(--line-height);
  color: var(--text-primary);
}

.mod-hub__desc {
  margin: var(--space-sm) 0 0;
  font-size: var(--font-sm);
  line-height: var(--line-height);
  color: var(--text-secondary);
}

.mod-hub__nav {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-12);
  padding: var(--space-12);
  background: var(--bg-card);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-lg);
  box-sizing: border-box;
}

.mod-hub__tab {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 40px;
  padding: var(--space-12) var(--space-lg);
  border: 1px solid transparent;
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--text-secondary);
  font-size: var(--font-md);
  line-height: var(--line-height);
  font-weight: 500;
  text-decoration: none;
  box-sizing: border-box;
  cursor: pointer;
  transition:
    color 0.15s ease,
    background-color 0.15s ease,
    border-color 0.15s ease;
}

.mod-hub__tab:hover {
  color: var(--text-primary);
  background: var(--hover-bg);
}

.mod-hub__tab--active {
  color: var(--color-primary);
  background: var(--el-color-primary-light-9);
  border-color: var(--el-color-primary-light-7);
  font-weight: 600;
}

.mod-hub__tab--active:hover {
  color: var(--color-primary);
  background: var(--el-color-primary-light-9);
}

@media (max-width: 768px) {
  .mod-hub__nav {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(6rem, 1fr));
    gap: var(--space-xs);
    padding: var(--space-sm);
  }

  .mod-hub__tab {
    padding: var(--space-sm) var(--space-xs);
    font-size: var(--font-sm);
    text-align: center;
  }
}
</style>
