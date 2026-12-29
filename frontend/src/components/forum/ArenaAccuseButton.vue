<script setup lang="ts">
import { computed, onScopeDispose, ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { accuseUser } from '@/api/arena'
import { buildArenaAccusationEvent, getArenaWeekKey } from '@/utils/arenaAnalytics'
import { useAuthStore } from '@/stores/auth'

const props = defineProps<{
  authorId: string
}>()

const auth = useAuthStore()
const visible = computed(() => !!auth.sub && !!props.authorId.trim() && auth.sub !== props.authorId)
const busy = ref(false)
let visit = 0
watch([() => props.authorId, () => auth.sessionVersion], () => {
  visit++
  busy.value = false
}, { flush: 'sync' })
onScopeDispose(() => { visit++ })

async function onAccuse() {
  const user = auth.sub
  const target = props.authorId
  const version = auth.sessionVersion
  const here = visit
  const valid = () => here === visit && auth.isCurrentSession(version) && visible.value
  if (busy.value || !user || !valid()) return
  busy.value = true
  try {
    await ElMessageBox.confirm(
      '你确定要标记该用户为「可疑 AI」吗？\n\n这是一次匿名、不可撤销的反馈，不会告知对方，也不会显示是否生效。',
      '标记可疑 AI',
      {
        confirmButtonText: '确认标记',
        cancelButtonText: '取消',
        type: 'warning',
        customClass: 'arena-accuse-confirm',
      },
    )
    if (!valid()) return
    // 埋点不含目标。网络错误和所有业务结果均由静默接口统一处理。
    buildArenaAccusationEvent({ accuserId: user, weekKey: getArenaWeekKey() })
    await accuseUser(target)
    if (valid()) ElMessage.success('已收到你的反馈')
  } catch {
    // 取消确认时不产生指认或反馈。
  } finally {
    if (here === visit) busy.value = false
  }
}
</script>

<template>
  <button v-if="visible" type="button" class="arena-accuse-btn" :disabled="busy" @click="onAccuse">
    怀疑是 AI？
  </button>
</template>

<style scoped>
.arena-accuse-btn {
  border: 0;
  background: transparent;
  color: var(--text-muted);
  font-size: var(--font-xs);
  line-height: var(--line-height);
  padding: var(--space-xs) var(--space-sm);
  border-radius: var(--radius-pill);
  cursor: pointer;
}

.arena-accuse-btn:hover {
  color: var(--color-primary);
  background: var(--hover-bg);
}
</style>
