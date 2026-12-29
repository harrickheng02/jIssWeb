<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { UserFilled, ArrowRight, SwitchButton } from '@element-plus/icons-vue'
import { logout } from '@/composables/logout'
import { useThemeStore } from '@/stores/theme'
import { useCurrentUser } from '@/composables/useCurrentUser'

const router = useRouter()
const theme = useThemeStore()
const { nickname: rawNickname, isLoggedIn, canModerate } = useCurrentUser()

const isAuthed = computed(() => isLoggedIn.value)

const account = ref<HTMLElement>()
const trigger = ref<HTMLButtonElement>()
const menu = ref<'closed' | 'hover' | 'pinned'>('closed')

// Hover is transient. A click, tap or native keyboard activation keeps the menu open.
function onHover(visible: boolean) {
  if (menu.value !== 'pinned') menu.value = visible ? 'hover' : 'closed'
}

function closeMenu() {
  menu.value = 'closed'
}

watch(isAuthed, closeMenu)
watch(() => menu.value !== 'closed', (open, _, onCleanup) => {
  if (!open) return
  function dismissOutside(event: Event) {
    if (!account.value?.contains(event.target as Node)) closeMenu()
  }
  function escape(event: KeyboardEvent) {
    if (event.key !== 'Escape') return
    closeMenu()
    if (account.value?.contains(document.activeElement)) trigger.value?.focus()
  }
  document.addEventListener('click', dismissOutside, true)
  document.addEventListener('focusin', dismissOutside)
  document.addEventListener('keydown', escape)
  onCleanup(() => {
    document.removeEventListener('click', dismissOutside, true)
    document.removeEventListener('focusin', dismissOutside)
    document.removeEventListener('keydown', escape)
  })
})

const displayName = computed(() => rawNickname.value?.trim() || '用户')

const avatarText = computed(() => {
  const n = displayName.value
  return n ? n.slice(0, 1).toUpperCase() : 'U'
})

function goAuth() {
  void router.push('/auth')
}

function onThemeDarkSwitch(value: string | number | boolean) {
  theme.setTheme(value === true ? 'dark' : 'light')
}

function goModeration() {
  closeMenu()
  void router.push({ name: 'moderation-audit' })
}

function goArenaDashboard() {
  closeMenu()
  void router.push({ name: 'admin-arena-dashboard' })
}
</script>

<template>
  <div v-if="!isAuthed" class="avatar-slot avatar-slot--guest">
    <div class="theme-switch-guest" title="深色模式">
      <el-switch aria-label="深色模式" :model-value="theme.mode === 'dark'" size="small" @change="onThemeDarkSwitch" />
    </div>
    <button
      type="button"
      class="avatar-trigger avatar-trigger--guest"
      aria-label="登录 / 注册"
      title="登录 / 注册"
      @click="goAuth"
    >
      <el-avatar :size="40" :icon="UserFilled" />
    </button>
  </div>

  <div v-else ref="account" class="avatar-slot">
    <el-popover
      placement="bottom-end"
      :width="280"
      role="dialog"
      title="账号菜单"
      trigger="hover"
      :trigger-keys="[]"
      :teleported="false"
      :tabindex="-1"
      :visible="menu !== 'closed'"
      @update:visible="onHover"
      :show-arrow="false"
      popper-class="topbar-user-popover"
      :offset="8"
      :hide-after="200"
    >
      <template #reference>
        <button
          ref="trigger"
          type="button"
          class="avatar-trigger avatar-trigger--user"
          title="账号菜单"
          aria-label="账号菜单"
          @click="menu = menu === 'pinned' ? 'closed' : 'pinned'"
        >
          <el-avatar :size="40">{{ avatarText }}</el-avatar>
        </button>
      </template>
      <div class="user-pop" @focusin="menu = 'pinned'">
        <div class="user-pop-head">
          <el-avatar :size="48">{{ avatarText }}</el-avatar>
          <div class="user-pop-meta">
            <div class="user-pop-name">{{ displayName }}</div>
          </div>
        </div>
        <el-divider class="user-pop-divider" />
        <router-link class="user-pop-row" to="/me" @click="closeMenu">
          <span>个人中心</span>
          <el-icon class="user-pop-row-icon"><ArrowRight /></el-icon>
        </router-link>
        <router-link class="user-pop-row" to="/me/points" @click="closeMenu">
          <span>侦探积分</span>
          <el-icon class="user-pop-row-icon"><ArrowRight /></el-icon>
        </router-link>
        <router-link class="user-pop-row" to="/skills" @click="closeMenu">
          <span>技能商店</span>
          <el-icon class="user-pop-row-icon"><ArrowRight /></el-icon>
        </router-link>
        <button v-if="canModerate" type="button" class="user-pop-row" @click="goModeration">
          <span>治理</span>
          <el-icon class="user-pop-row-icon"><ArrowRight /></el-icon>
        </button>
        <button v-if="canModerate" type="button" class="user-pop-row" @click="goArenaDashboard">
          <span>运营仪表盘</span>
          <el-icon class="user-pop-row-icon"><ArrowRight /></el-icon>
        </button>
        <div class="user-pop-theme">
          <span class="user-pop-theme-label">深色模式</span>
          <el-switch aria-label="深色模式" :model-value="theme.mode === 'dark'" size="small" @change="onThemeDarkSwitch" />
        </div>
        <el-divider class="user-pop-divider" />
        <button type="button" class="user-pop-row user-pop-row--logout" @click="logout">
          <span>退出登录</span>
          <el-icon class="user-pop-row-icon"><SwitchButton /></el-icon>
        </button>
      </div>
    </el-popover>
  </div>
</template>

<style scoped>
.avatar-slot {
  display: flex;
  align-items: center;
  flex-shrink: 0;
}

.avatar-slot--guest {
  gap: var(--space-12);
}

.theme-switch-guest {
  display: flex;
  align-items: center;
}

.avatar-trigger {
  padding: 0;
  border: 0;
  background: none;
  font: inherit;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  cursor: pointer;
  border-radius: 50%;
  outline: none;
}

.avatar-trigger:focus-visible {
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--color-primary) 35%, transparent);
}

.avatar-trigger--guest :deep(.el-avatar) {
  background: var(--hover-bg);
  color: var(--text-secondary);
}

.avatar-trigger--user:hover :deep(.el-avatar) {
  opacity: 0.92;
}

.user-pop-head {
  display: flex;
  align-items: center;
  gap: var(--space-12);
}

.user-pop-meta {
  min-width: 0;
  flex: 1;
}

.user-pop-name {
  font-size: var(--font-md);
  font-weight: 600;
  color: var(--color-primary);
  line-height: 1.4;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.user-pop {
  max-height: calc(100dvh - 4 * var(--space-xl));
  overflow-y: auto;
}

.user-pop-divider {
  margin: var(--space-12) 0;
}

.user-pop-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  padding: var(--space-sm) var(--space-xs);
  border: none;
  background: none;
  font-size: var(--font-sm);
  color: var(--text-primary);
  text-decoration: none;
  cursor: pointer;
  border-radius: var(--radius-md);
  box-sizing: border-box;
  line-height: var(--line-height);
}

.user-pop-row:hover {
  background: var(--hover-bg);
}

.user-pop-row-icon {
  color: var(--text-muted);
  font-size: var(--font-sm);
}

.user-pop-theme {
  display: flex;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  padding: var(--space-sm) var(--space-xs);
  border-radius: var(--radius-md);
  box-sizing: border-box;
}

.user-pop-theme:hover {
  background: var(--hover-bg);
}

.user-pop-theme-label {
  font-size: var(--font-sm);
  color: var(--text-primary);
  line-height: var(--line-height);
}

.user-pop-row--logout {
  margin-top: var(--space-xs);
  color: var(--text-secondary);
}

.user-pop-row--logout:hover {
  color: var(--el-color-danger);
  background: var(--el-color-danger-light-9);
}
</style>

<style>
/* Element Plus also uses the popover title as the dialog's accessible name. */
.topbar-user-popover .el-popover__title {
  display: none;
}

.topbar-user-popover.el-popper {
  padding: var(--space-md);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-popover);
}
</style>
