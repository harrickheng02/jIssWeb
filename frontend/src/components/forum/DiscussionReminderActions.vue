<script setup lang="ts">
import { computed, nextTick, ref } from 'vue'
import type { DiscussionReminder, ReminderReaction, ReminderReason } from '@/api/discussionReminders'
import { reminderFeedback, reminderReasons } from '@/constants/discussionReminders'

const props = defineProps<{
  id: string
  reminder: DiscussionReminder
  result: boolean
  busy: boolean
  failed: boolean
}>()
const emit = defineEmits<{ react: [reaction: ReminderReaction] }>()
const open = ref(false)
const reason = ref<ReminderReason>()
const form = ref<HTMLFormElement>()
const toggle = ref<HTMLButtonElement>()
const active = computed(() => !props.result && props.reminder.status === 'active')
const guidance = computed(() => {
  const { status, kind, outcome } = props.reminder
  if (status === 'withdrawn') return outcome === 'upheld'
    ? '复核时曾维持这条提醒，现已撤销。' : '这条交流提醒已撤销，无需处理。'
  if (status === 'upheld') return '复核已完成，运营者维持了这条提醒。'
  if (status === 'requested') return '正在等待复核。结果会通过系统通知送达。'
  return kind === 'personal_attack' ? '请围绕观点讨论，避免针对对方本人。'
    : '请放缓语气，避免使用过激措辞。'
})

async function showForm(value: boolean) {
  reason.value = undefined
  open.value = value
  await nextTick()
  if (value) form.value?.querySelector('input')?.focus()
  else toggle.value?.focus()
}

function submit() {
  if (reason.value && !props.busy) emit('react', { type: 'request-review', reason: reason.value })
}
</script>

<template>
  <section class="reminder" aria-label="交流提醒详情" :aria-busy="busy">
    <p class="reminder__guidance">{{ guidance }}</p>
    <p class="reminder__hint">这条提醒不会公开，也不计入账号处罚。</p>
    <p v-if="!result && reminder.feedback" class="reminder__hint">已反馈 · {{ reminderFeedback[reminder.feedback] }}</p>
    <p v-if="!result && reminder.reviewReason" class="reminder__hint">复核理由 · {{ reminderReasons[reminder.reviewReason] }}</p>
    <div v-if="active && !open" class="reminder__actions">
      <template v-if="!reminder.feedback">
        <el-button
          v-for="(label, value) in reminderFeedback" :key="value"
          :disabled="busy" plain @click="emit('react', { type: 'feedback', value })"
        >{{ label }}</el-button>
      </template>
      <button ref="toggle" class="reminder__request" type="button" :disabled="busy" @click="showForm(true)">
        申请复核
      </button>
    </div>
    <form v-else-if="active" ref="form" @submit.prevent="submit" @keydown.esc.prevent="!busy && showForm(false)">
      <fieldset :disabled="busy">
        <legend>选择复核理由</legend>
        <label v-for="(label, value) in reminderReasons" :key="value">
          <input v-model="reason" type="radio" :value="value" :name="'review-' + id" />
          {{ label }}
        </label>
      </fieldset>
      <div class="reminder__actions">
        <el-button type="primary" native-type="submit" :disabled="!reason || busy">提交复核</el-button>
        <el-button native-type="button" :disabled="busy" @click="showForm(false)">取消</el-button>
      </div>
    </form>
    <p v-if="failed && active" role="alert">提交未成功，请重试。</p>
  </section>
</template>

<style scoped>
.reminder {
  flex: 1 1 100%;
  min-width: 0;
  padding: var(--space-12) 0 0 var(--space-md);
  border-top: 1px solid var(--border-color);
}
p, fieldset, legend { padding: 0; margin: 0; border: 0; }
.reminder__guidance { font-weight: 500; }
.reminder__hint, [role="alert"] { color: var(--text-secondary); margin-top: var(--space-xs); }
.reminder__actions, fieldset {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: var(--space-sm);
  margin-top: var(--space-12);
  min-width: 0;
}
.reminder__actions > * { margin: 0; min-height: var(--space-xl); }
.reminder__request {
  padding: 0 var(--space-sm);
  color: var(--color-primary);
  background: transparent;
  border: 0;
  font: inherit;
  cursor: pointer;
}
.reminder__request:disabled { color: var(--text-secondary); cursor: default; }
.reminder__request:hover:not(:disabled) { text-decoration: underline; }
legend { margin-bottom: var(--space-xs); font-weight: 600; }
label { display: inline-flex; align-items: center; gap: var(--space-xs); cursor: pointer; min-height: var(--space-xl); }
input { margin: 0; accent-color: var(--color-primary); }
@media (max-width: 480px) {
  .reminder { padding-left: 0; }
  fieldset { align-items: stretch; flex-direction: column; gap: var(--space-xs); }
  .reminder__actions > *, label { min-height: 2.75rem; }
}
</style>
