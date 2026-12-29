<script setup lang="ts">
import { onScopeDispose, ref } from 'vue'
import { getSkillOrders, type SkillOrder } from '@/api/accounting'
import { isSkillOrder } from '@/composables/useSkillOrders'
import { useAuthStore } from '@/stores/auth'

const auth = useAuthStore()
const version = auth.sessionVersion
const items = ref<SkillOrder[]>([])
const before = ref<string>()
const loading = ref(false)
const error = ref(false)
const time = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'medium', timeStyle: 'short' })
let active = true
onScopeDispose(() => { active = false })
const current = () => active && auth.isCurrentSession(version) && !!auth.sub

async function load() {
  if (loading.value || !current()) return
  loading.value = true
  error.value = false
  try {
    const result = await getSkillOrders(before.value)
    if (!current()) return
    if (!result.success || !Array.isArray(result.data?.items) || !result.data.items.every(isSkillOrder)) {
      error.value = true
      return
    }
    items.value.push(...result.data.items)
    before.value = result.data.nextCursor ?? undefined
  } catch {
    if (current()) error.value = true
  } finally {
    if (current()) loading.value = false
  }
}

void load()
</script>

<template>
  <section class="forum-card orders" aria-label="购买记录" :aria-busy="loading">
    <header>
      <h2>购买记录</h2>
      <span>仅显示启用订单记录后的购买。更早的支出可在积分明细中查看。</span>
    </header>
    <ul v-if="items.length">
      <li v-for="item in items" :key="item.orderId">
        <div class="order-main">
          <strong>{{ item.name }}</strong>
          <span class="status" :class="{ available: item.status === 'available' }">
            {{ item.status === 'used' ? '已使用' : item.status === 'available' ? '可使用' : '正在发放' }}
          </span>
          <span class="amount">−{{ item.price }} 积分</span>
        </div>
        <div class="order-meta">
          <time :datetime="item.purchasedAtUtc">{{ time.format(new Date(item.purchasedAtUtc)) }}</time>
          <span>付款后余额 {{ item.balanceAfter }}</span>
        </div>
        <details>
          <summary>订单号</summary>
          <code>{{ item.orderId }}</code>
        </details>
      </li>
    </ul>
    <p v-if="loading" role="status">正在读取购买记录…</p>
    <div v-else-if="error" role="alert">
      暂时无法读取购买记录。
      <el-button link type="primary" @click="load">重试</el-button>
    </div>
    <p v-else-if="!items.length">暂无购买记录</p>
    <el-button v-else-if="before" plain @click="load">加载更多</el-button>
  </section>
</template>

<style scoped>
.orders { margin-top: var(--space-md); font-variant-numeric: tabular-nums; }
h2, p, ul { margin: 0; }
h2, strong, .amount { color: var(--text-primary); font-weight: 600; }
h2 { font-size: var(--font-lg); }
header, .order-main, .order-meta {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: var(--space-sm);
}
header { margin-bottom: var(--space-12); }
header span, .status, .order-meta, details { font-size: var(--font-xs); }
ul { padding: 0; list-style: none; }
li { padding: var(--space-12) 0; border-top: 1px solid var(--border-color); }
.status { border-radius: var(--radius-pill); background: var(--hover-bg); padding: 0 var(--space-sm); }
.available, summary { color: var(--color-primary); }
.amount { margin-left: auto; }
.order-meta { justify-content: space-between; margin: var(--space-xs) 0; }
summary { cursor: pointer; width: fit-content; }
code { overflow-wrap: anywhere; user-select: all; }
</style>
