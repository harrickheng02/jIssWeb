<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { ForumPostDetail } from '@/api/clients'

const props = defineProps<{
  inquiry: NonNullable<ForumPostDetail['myInquiry']>
  locked?: boolean
  unavailable?: boolean
  pending: boolean
}>()
defineEmits<{ reply: [] }>()

const deadline = computed(() => new Date(props.inquiry.respondByUtc))
const expired = ref(false)
watch(deadline, (date, _, onCleanup) => {
  const remaining = date.getTime() - Date.now() - (props.inquiry.clockOffsetMs ?? 0)
  expired.value = !(remaining > 0)
  if (expired.value) return
  const timer = window.setTimeout(() => { expired.value = true }, remaining)
  onCleanup(() => window.clearTimeout(timer))
}, { immediate: true })
</script>

<template>
  <div class="inquiry-status" role="status">
    <span v-if="inquiry.responded">你已回应这条质询。</span>
    <span v-else-if="expired">
      这条质询的回应期已结束。<template v-if="pending">你的回复已按时提交，审核通过后仍计为回应。</template>
    </span>
    <span v-else-if="pending">你的回复正在审核，公开后将计为回应。</span>
    <span v-else-if="locked">这条质询已锁定，暂时无法回复。</span>
    <span v-else-if="unavailable">暂时无法核对你的回复，请刷新后再试。</span>
    <template v-else>
      <span>
        这条质询是向你提出的。请在
        <time :datetime="inquiry.respondByUtc">{{ deadline.toLocaleString('zh-CN', { dateStyle: 'medium', timeStyle: 'short' }) }}</time>
        前提交回复。待审回复通过后按提交时间认定。
      </span>
      <el-button type="primary" link @click="$emit('reply')">去回复</el-button>
    </template>
  </div>
</template>

<style scoped>
.inquiry-status {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm);
  margin-top: var(--space-md);
  padding: var(--space-12) var(--space-md);
  background: var(--hover-bg);
  border-radius: var(--radius-md);
  color: var(--text-secondary);
  font-size: var(--font-sm);
  line-height: var(--line-height);
}
time { color: var(--text-primary); font-weight: 600; }
</style>
