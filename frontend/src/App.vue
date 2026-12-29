<script setup lang="ts">
import { computed, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { forumScopeKey } from '@/utils/forumScope'
import { useAuthStore } from '@/stores/auth'
import AppHeader from '@/components/layout/AppHeader.vue'
import AppFooter from '@/components/layout/AppFooter.vue'
import LegalDialogs from '@/components/legal/LegalDialogs.vue'

const route = useRoute()
const router = useRouter()
const auth = useAuthStore()

// Also leave protected content on a logout or account switch from another tab.
watch(() => auth.sub, (current, previous) => {
  if (previous && current !== previous && route.meta.requiresAuth) void router.replace({ name: 'home' })
})
// 仅同账号、同权限的续期保留编辑输入。板块或角色变化时重取帖子和回复。
const detailKey = computed(() => route.name === 'post-detail'
  ? JSON.stringify([route.params.id, auth.sub, auth.sessionVersion, forumScopeKey(auth)])
  : undefined)
const showAppShell = computed(() => !route.meta.hideAppShell)
</script>

<template>
  <div class="app-layout">
    <AppHeader v-if="showAppShell" />
    <main class="app-main">
      <router-view :key="detailKey" />
    </main>
    <AppFooter v-if="showAppShell" />
    <LegalDialogs />
  </div>
</template>

<style scoped>
.app-layout {
  min-height: 100vh;
  display: flex;
  flex-direction: column;
  background: var(--bg-main);
  color: var(--text-primary);
}

.app-main {
  flex: 1;
  width: 100%;
  min-height: 0;
}
</style>
