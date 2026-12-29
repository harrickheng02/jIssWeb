<script setup lang="ts">
import { useRoute } from 'vue-router'
import AgentAccessPanel from '@/components/moderation/AgentAccessPanel.vue'
import ResearchAccessPanel from '@/components/moderation/ResearchAccessPanel.vue'
import { useAuthStore } from '@/stores/auth'
import '@/styles/access.css'

const route = useRoute()
const auth = useAuthStore()
</script>

<template>
  <section v-if="auth.canAdmin" class="access-panel access-console" aria-label="接入授权">
    <nav class="access-tabs" aria-label="接入类型">
      <RouterLink :to="{ name: 'moderation-access' }" :class="{ selected: !route.query.panel }">Agent 凭证</RouterLink>
      <RouterLink
        :to="{ name: 'moderation-access', query: { panel: 'research' } }"
        :class="{ selected: route.query.panel === 'research' }"
      >研究授权</RouterLink>
    </nav>
    <AgentAccessPanel v-if="route.query.panel === undefined" :key="'agent-' + auth.sessionVersion" />
    <ResearchAccessPanel v-else-if="route.query.panel === 'research'" :key="'research-' + auth.sessionVersion" />
    <p v-else role="alert">请选择有效的接入类型。</p>
  </section>
  <p v-else role="alert">仅管理员可以管理接入授权。</p>
</template>

<style scoped>
.access-console {
  background: var(--bg-card);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-lg);
  padding: var(--space-md) var(--space-lg);
}
@media (max-width: 600px) {
  .access-console { padding: var(--space-12); }
}
</style>
