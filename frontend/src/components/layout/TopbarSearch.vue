<script setup lang="ts">
import { onScopeDispose, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Search } from '@element-plus/icons-vue'
import { firstQueryString } from '@/utils/routeQuery'

const route = useRoute()
const router = useRouter()
const keyword = ref('')

let debounceTimer: ReturnType<typeof setTimeout> | undefined

function cancelSearch() {
  clearTimeout(debounceTimer)
  debounceTimer = undefined
}

watch(() => route.fullPath, () => {
  cancelSearch()
  keyword.value = route.name === 'home' ? firstQueryString(route.query.q) : ''
}, { immediate: true })
onScopeDispose(cancelSearch)
// 懒加载路由可能比防抖更慢，导航开始时就取消尚未发出的搜索。
onScopeDispose(router.beforeEach(cancelSearch))

function submitImmediate() {
  cancelSearch()
  const q = keyword.value.trim()
  if (route.name === 'home') {
    if (q === firstQueryString(route.query.q)) return
    void router.replace({ name: 'home', query: { ...route.query, q: q || undefined } })
  } else if (q) {
    void router.push({ name: 'home', query: { q } })
  }
}

function scheduleSearch() {
  cancelSearch()
  debounceTimer = setTimeout(submitImmediate, 300)
}
</script>

<template>
  <div class="search-box">
    <el-input
      v-model="keyword"
      class="search-input"
      aria-label="搜索帖子"
      placeholder="搜索帖子"
      clearable
      @input="scheduleSearch"
      @keyup.enter="submitImmediate"
    >
      <template #suffix>
        <button type="button" class="search-suffix" aria-label="搜索" @click.stop="submitImmediate">
          <el-icon><Search /></el-icon>
        </button>
      </template>
    </el-input>
  </div>
</template>

<style scoped>
.search-box {
  min-width: 200px;
}

.search-input {
  width: 224px;
}

.search-input :deep(.el-input__wrapper) {
  border-radius: var(--radius-pill);
}

.search-suffix {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  border: 0;
  background: none;
  padding: 0;
  font: inherit;
  cursor: pointer;
  color: var(--text-secondary);
}

.search-suffix:hover {
  color: var(--color-primary);
}

@media (max-width: 900px) {
  .search-box {
    min-width: 0;
  }

  .search-input {
    width: 100%;
  }
}
</style>
