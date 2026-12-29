<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import type { PersonalContentState } from '@/api/clients'
import { personalListQuery, type PersonalListStatus } from '@/composables/usePersonalContentPage'

const props = defineProps<{ noun: '帖子' | '回复' | '收藏'; status: PersonalListStatus }>()
defineEmits<{ reload: [] }>()
const route = useRoute()
const router = useRouter()
const filters = [
  { value: 'all', label: '全部' },
  { value: 'published', label: '已发布' },
  { value: 'pending_review', label: '审核中' },
] as const
const emptyLabel = computed(() => {
  const label = filters.find(tab => tab.value === props.status.state)?.label
  return '暂无' + (label && label !== '全部' ? label + '的' : '') + props.noun
})

function target(page: number, state?: PersonalContentState) {
  return { path: route.path, query: personalListQuery(page, state) }
}

function changePage(page: number) {
  if (props.status.loading || page < 1 || page > props.status.totalPages) return
  void router.replace(target(page, props.status.state))
}
</script>

<template>
  <section class="me-content" :aria-label="'我的' + noun" :aria-busy="status.loading">
    <header class="content-header">
      <h1>我的{{ noun }}</h1>
      <el-button v-if="!status.invalid && !status.error" :disabled="status.loading" @click="$emit('reload')">
        刷新
      </el-button>
    </header>
    <nav v-if="noun !== '收藏'" :aria-label="noun + '状态'" class="filters">
      <RouterLink
        v-for="tab in filters"
        :key="tab.value"
        :to="target(1, tab.value)"
        replace
        :aria-current="!status.invalid && status.state === tab.value ? 'page' : 'false'"
      >
        {{ tab.label }}
      </RouterLink>
    </nav>
    <div v-else class="list-hint">按收藏时间倒序，仅显示公开帖子</div>

    <div v-if="status.invalid" role="alert" class="list-message">
      页码或筛选条件无效
      <RouterLink replace :to="target(1)">返回首页</RouterLink>
    </div>
    <div v-else-if="status.error" role="alert" class="list-message">
      {{ status.error }}
      <el-button @click="$emit('reload')">重试</el-button>
    </div>
    <el-skeleton v-else-if="status.loading && status.empty" :rows="6" animated />
    <div v-else-if="status.empty" class="list-message" role="status">{{ emptyLabel }}</div>
    <template v-else>
      <slot />
      <nav v-if="status.totalPages > 1" class="pager" :aria-label="noun + '分页'">
        <el-button :disabled="status.loading || status.page <= 1" @click="changePage(status.page - 1)">
          上一页
        </el-button>
        <span aria-live="polite">第 {{ status.page }} / {{ status.totalPages }} 页</span>
        <el-button :disabled="status.loading || status.page >= status.totalPages" @click="changePage(status.page + 1)">
          下一页
        </el-button>
      </nav>
    </template>
  </section>
</template>

<style scoped>
.me-content {
  display: flex;
  flex-direction: column;
  gap: var(--space-md);
}

.content-header,
.filters,
.pager,
.list-message {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: var(--space-sm);
}

.content-header {
  justify-content: space-between;
}

h1 {
  font-size: var(--font-xl);
  margin: 0;
}

.filters a {
  padding: var(--space-sm) var(--space-12);
  border-radius: var(--radius-pill);
  font-size: var(--font-sm);
  color: var(--text-secondary);
  text-decoration: none;
}

.filters a:hover {
  color: var(--color-primary-active);
}

.filters a[aria-current="page"] {
  color: var(--bg-card);
  background: var(--color-primary-active);
}

.list-hint,
.list-message,
.pager {
  color: var(--text-secondary);
  font-size: var(--font-sm);
  line-height: var(--line-height);
}

.list-message {
  padding: var(--space-lg) var(--space-md);
  border-radius: var(--radius-lg);
  background: var(--bg-card);
}

.list-message a {
  color: var(--color-primary-active);
}

.pager {
  justify-content: center;
}
</style>
