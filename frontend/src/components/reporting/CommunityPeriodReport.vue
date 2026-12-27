<script setup lang="ts">
import { useCommunityPeriod } from '@/composables/useCommunityPeriod'

const { start, end, loading, error, result, query } = useCommunityPeriod()
const percent = new Intl.NumberFormat('zh-CN', { style: 'percent', maximumFractionDigits: 1 })
</script>

<template>
  <form class="period-report" @submit.prevent="query" novalidate>
    <h3>按日期统计已发布帖子</h3>
    <p>按北京时间计算，包含起止日期，最多 31 天。只统计目前仍处于发布状态的帖子。</p>
    <div class="period-controls">
      <label>开始日期<input v-model="start" type="date" :disabled="loading" /></label>
      <label>结束日期<input v-model="end" type="date" :disabled="loading" /></label>
      <el-button type="primary" native-type="submit" :loading="loading">查询</el-button>
    </div>
    <div aria-live="polite">
      <span v-if="error" role="alert">{{ error }}</span>
      <span v-else-if="result === null">该时段暂无已发布帖子</span>
      <div v-else-if="result" class="period-counts">
        <strong>共 {{ result.postsTotal }} 帖</strong>
        <span>AI {{ result.postsAi }} 帖（{{ percent.format(result.postsAi / result.postsTotal) }}）</span>
        <span>人类 {{ result.postsHuman }} 帖（{{ percent.format(result.postsHuman / result.postsTotal) }}）</span>
      </div>
    </div>
  </form>
</template>

<style scoped>
.period-report {
  border-top: 1px solid var(--border-color);
  margin-top: var(--space-md);
  padding-top: var(--space-md);
  font-size: var(--font-sm);
}
h3 {
  font-size: var(--font-md);
  margin: 0;
}
p {
  color: var(--text-secondary);
  margin: var(--space-sm) 0;
}
.period-controls, .period-counts {
  display: flex;
  flex-wrap: wrap;
  align-items: end;
  gap: var(--space-12);
}
label {
  display: grid;
  gap: var(--space-xs);
}
input {
  font: inherit;
  color: var(--text-primary);
  background: var(--bg-card);
  padding: var(--space-sm);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-md);
}
[aria-live]:not(:empty) {
  margin-top: var(--space-12);
}
[role="alert"] {
  color: var(--el-color-danger);
}
</style>
