<script setup lang="ts">
import { Bell } from '@element-plus/icons-vue'
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { useCurrentUser } from '@/composables/useCurrentUser'
import { useNotificationBadge } from '@/composables/useNotificationBadge'
import TopbarSearch from '@/components/layout/TopbarSearch.vue'
import HeaderUserMenu from '@/components/layout/HeaderUserMenu.vue'

const router = useRouter()
const { isLoggedIn } = useCurrentUser()
const { unreadCount, unreadBadgeValue } = useNotificationBadge({
  onRouteChange: (handler) => router.afterEach(handler),
})

const navItems = [
  { id: 'home', label: '首页' },
  { id: 'boards', label: '板块' },
  { id: 'hot', label: '热门' },
]

const isAuthed = computed(() => isLoggedIn.value)

function handleCreatePost() {
  if (!isAuthed.value) {
    void router.push('/auth')
    return
  }
  ElMessage.info('发帖功能开发中')
}

function handleOpenPlaceholder(name: string) {
  ElMessage.info(`${name}页面开发中`)
}

function handleNavClick(id: string, label: string) {
  if (id === 'home') {
    void router.push('/')
    return
  }
  handleOpenPlaceholder(label)
}
</script>

<template>
  <header class="topbar">
    <div class="topbar-inner">
      <div class="brand-wrap">
        <router-link class="brand" to="/">JIssWeb</router-link>
        <nav class="main-nav">
          <el-button
            v-for="item in navItems"
            :key="item.id"
            link
            class="nav-btn"
            @click="handleNavClick(item.id, item.label)"
          >
            {{ item.label }}
          </el-button>
        </nav>
      </div>

      <TopbarSearch class="topbar-search" />
      <div class="topbar-actions">
        <router-link v-if="isAuthed" to="/notifications" class="notify-link">
          <el-badge :value="unreadBadgeValue" :hidden="unreadCount === 0" class="notify-badge">
            <el-button :icon="Bell" circle aria-label="通知" />
          </el-badge>
        </router-link>
        <el-button type="primary" @click="handleCreatePost">发帖</el-button>
        <HeaderUserMenu />
      </div>
    </div>
  </header>
</template>

<style scoped>
.topbar {
  position: sticky;
  top: 0;
  z-index: 100;
  background: var(--bg-header);
  border-bottom: 1px solid var(--border-color);
  backdrop-filter: blur(8px);
}

.topbar-inner {
  max-width: var(--container-max);
  margin: 0 auto;
  padding: var(--space-12) var(--space-md);
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: var(--space-12);
}

.brand-wrap,
.topbar-actions,
.main-nav {
  display: flex;
  align-items: center;
  gap: var(--space-12);
}

.brand {
  font-size: var(--font-brand);
  font-weight: 700;
  color: var(--text-primary);
  text-decoration: none;
  line-height: var(--line-height);
}

.nav-btn {
  color: var(--text-secondary);
  text-decoration: none;
  font-size: var(--font-sm);
}

.topbar-search {
  margin-inline-start: auto;
}

.notify-link {
  display: inline-flex;
  align-items: center;
  text-decoration: none;
}

.notify-badge :deep(.el-badge__content) {
  border: none;
  /* 让 99+ 仍靠在铃铛上，避免盖住发帖按钮。 */
  translate: -40%;
}

@media (max-width: 900px) {
  .topbar-search {
    width: 100%;
  }

  .nav-btn {
    min-height: var(--space-xl);
  }
}

@media (max-width: 767px) {
  .topbar-inner {
    display: grid;
    grid-template-columns: auto minmax(0, 1fr);
    gap: var(--space-sm);
    padding: var(--space-sm);
  }

  .brand-wrap {
    display: contents;
  }

  .brand {
    justify-self: start;
  }

  .topbar-actions {
    grid-area: 1 / 2;
    justify-self: end;
    gap: var(--space-sm);
  }

  .notify-link {
    margin-inline-end: var(--space-xs);
  }

  .main-nav {
    gap: var(--space-xs);
  }

  .nav-btn {
    margin-inline-start: 0;
  }
}
</style>
