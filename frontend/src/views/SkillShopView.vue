<script setup lang="ts">
import { computed, type Component } from 'vue'
import { ChatDotRound, DataAnalysis, Lock, Refresh } from '@element-plus/icons-vue'
import SkillOrderHistory from '@/components/forum/SkillOrderHistory.vue'
import PointsGuide from '@/components/forum/PointsGuide.vue'
import ArenaAccuseButton from '@/components/forum/ArenaAccuseButton.vue'
import { useSkillShop, type SkillTarget } from '@/composables/useSkillShop'

const props = defineProps<{ target?: SkillTarget }>()
const {
  shop, skills, refreshing, loadError, busy, disabled, canUse, confirming, pending,
  attempts, historyVersion,
  manualTarget, question, isSelf, words, receipt, feedback, refresh, submit,
} = useSkillShop(() => props.target)

const details: Record<string, { icon: Component; text: string }> = {
  behavior_scan: { icon: DataAnalysis, text: '统计对方近 7 天的公开帖子和回复，查看出现最多的 20 个词。' },
  death_shield: { icon: Lock, text: '下次指认失误时自动抵消该次扣分。每次结算最多使用一份。' },
  public_inquiry: { icon: ChatDotRound, text: '发一篇公开帖向对方提问。帖子公开后，系统会在 24 小时回应期内通知对方。' },
}
const canChoose = computed(() => skills.value.some(s => s.owned && s.skillId !== 'death_shield'))
</script>

<template>
  <section class="skill-shop" :class="{ compact: target }" aria-label="侦探技能商店" :aria-busy="busy">
    <header class="shop-head">
      <div>
        <h1 v-if="!target">侦探技能商店</h1>
        <p v-if="target" class="recipient">当前对象 <strong>{{ target.label }}</strong></p>
        <p v-else>在帖子或回复下选择「侦探技能」，就能对该作者使用技能。</p>
      </div>
      <div class="wallet">
        <strong v-if="shop">{{ shop.balance }} 积分</strong>
        <RouterLink :to="{ name: 'me-points' }">积分明细</RouterLink>
        <el-button v-if="shop" link :icon="Refresh" aria-label="刷新余额和库存" :disabled="busy" @click="refresh" />
      </div>
    </header>

    <div v-if="loadError" class="load-state" role="alert">
      <span>{{ shop ? '余额和库存可能已变化，请刷新后再操作。' : '暂时无法读取余额和库存。' }}</span>
      <el-button type="primary" plain :loading="refreshing" @click="refresh">重试</el-button>
    </div>
    <p v-else-if="!shop && refreshing" role="status">正在读取余额和库存…</p>

    <template v-if="shop">
      <PointsGuide
        v-if="!loadError && !words && !receipt && !Object.keys(attempts).length && shop.balance === 0 && skills.every(s => !s.owned)"
        :author-id="target?.id"
      />
      <div v-if="!target && canChoose" class="manual-target">
        <label for="skill-recipient">手动指定对象</label>
        <el-input
          id="skill-recipient" v-model="manualTarget" autocomplete="off" :disabled="busy" aria-describedby="skill-target-hint"
          placeholder="输入对方的用户 ID" clearable
        />
        <span v-if="isSelf" id="skill-target-hint" role="alert">不能对自己使用技能</span>
        <small v-else id="skill-target-hint">请核对用户 ID，填错也会消耗次数。建议从帖子或回复选择作者。</small>
      </div>

      <div class="skill-grid">
        <article v-for="skill in skills" :key="skill.skillId" class="forum-card skill">
          <div class="skill-head">
            <component :is="details[skill.skillId]?.icon" class="symbol" aria-hidden="true" />
            <h2>{{ skill.name }}</h2>
            <span class="stock" :class="{ stocked: skill.owned }">可用 {{ skill.owned }} 次</span>
          </div>
          <p class="description">{{ details[skill.skillId]?.text }}</p>
          <div v-if="confirming === skill.skillId" class="purchase confirmation">
            <strong v-if="attempts[skill.skillId]?.state === 'missing'">沿用原订单号，若上次未扣款，将扣除 {{ skill.price }} 积分。</strong>
            <strong v-else>扣除 {{ skill.price }} 积分</strong>
            <div>
              <el-button link :disabled="busy" @click="confirming = ''">取消</el-button>
              <el-button type="primary" :loading="pending === 'buy'" @click="submit('buy', skill)">
                {{ attempts[skill.skillId]?.state === 'missing' ? '确认重试' : '确认购买' }}
              </el-button>
            </div>
          </div>
          <div v-else-if="attempts[skill.skillId]" class="order-check">
            <p v-if="attempts[skill.skillId].state === 'processing'" role="status">
              已扣 {{ attempts[skill.skillId].price }} 积分，技能正在发放。
            </p>
            <p v-else role="alert">
              购买结果未确认。{{ attempts[skill.skillId].state === 'missing' ? '暂未查到订单，可核对或重试原单。' : '请先核对订单，避免重复扣款。' }}
            </p>
            <details>
              <summary>订单号</summary>
              <code>{{ attempts[skill.skillId].orderId }}</code>
            </details>
            <div class="purchase">
              <el-button plain :disabled="busy || !!confirming" @click="refresh">核对订单</el-button>
              <el-button
                v-if="attempts[skill.skillId].state === 'missing'" type="primary"
                :disabled="disabled || !!confirming" @click="confirming = skill.skillId"
              >重试原单</el-button>
            </div>
          </div>
          <div v-else class="purchase">
            <span><strong>{{ skill.price }}</strong> 积分 / 次</span>
            <el-button
              type="primary" :plain="skill.owned > 0"
              :disabled="disabled || !!confirming || shop.balance < skill.price"
              @click="confirming = skill.skillId"
            >
              {{ shop.balance < skill.price ? '还差 ' + (skill.price - shop.balance) + ' 分' : skill.owned ? '再买一次' : '购买一次' }}
            </el-button>
          </div>
          <p
            v-if="feedback?.skillId === skill.skillId" class="feedback" :class="{ error: feedback.error }"
            :role="feedback.error ? 'alert' : 'status'"
          >{{ feedback.text }}</p>

          <template v-if="skill.skillId === 'behavior_scan'">
            <div v-if="skill.owned" class="usage">
              <el-button type="primary" :disabled="!canUse" :loading="pending === 'scan'" @click="submit('scan', skill)">
                扫描一次
              </el-button>
              <small>消耗 1 次，结果为空也会扣次</small>
            </div>
            <div v-if="words" class="receipt" role="status">
              <template v-if="words.length">
                <strong>近 7 天高频词</strong>
                <ul class="words">
                  <li v-for="word in words" :key="word.word">
                    {{ word.word }} <span>{{ word.count }} 次</span>
                  </li>
                </ul>
              </template>
              <p v-else>近 7 天没有可统计的公开发言。</p>
              <ArenaAccuseButton v-if="target" :author-id="target.id" />
            </div>
          </template>

          <template v-if="skill.skillId === 'public_inquiry'">
            <div v-if="skill.owned" class="usage">
              <el-input
                v-model="question" type="textarea" :rows="3" :readonly="busy" aria-label="质询内容"
                :disabled="!target && (!manualTarget.trim() || isSelf)"
                placeholder="写下你的问题，请勿填写对方的个人信息"
              />
              <el-button type="primary" :disabled="!canUse || !question.trim()" :loading="pending === 'ask'" @click="submit('ask', skill)">
                发布质询
              </el-button>
              <small>消耗 1 次，问题将以你的名义公开</small>
            </div>
            <div v-if="receipt" class="receipt" role="status">
              {{ receipt.state === 'pending_review' ? '质询已提交审核' : '质询已发布' }}
              <RouterLink :to="{ name: 'post-detail', params: { id: receipt.postId } }">查看帖子</RouterLink>
            </div>
          </template>
        </article>
      </div>
    </template>
    <SkillOrderHistory v-if="!target && (shop || loadError)" :key="historyVersion" />
  </section>
</template>

<style scoped>
.skill-shop {
  max-width: var(--container-max);
  margin: 0 auto;
  padding: var(--space-lg) var(--space-md);
  font-size: var(--font-sm);
  line-height: var(--line-height);
  color: var(--text-secondary);
  box-sizing: border-box;
}
.compact { padding: 0; }
.shop-head, .wallet, .skill-head, .purchase, .manual-target, .load-state {
  display: flex;
  align-items: center;
  gap: var(--space-sm);
  flex-wrap: wrap;
}
.shop-head, .purchase { justify-content: space-between; }
.shop-head, .manual-target, .load-state { margin-bottom: var(--space-md); }
h1, h2, p, ul { margin: 0; }
h1, h2, strong { color: var(--text-primary); font-weight: 600; }
h1 { font-size: var(--font-xxl); margin-bottom: var(--space-xs); }
h2, .recipient strong, .purchase span strong { font-size: var(--font-lg); }
.recipient { overflow-wrap: anywhere; }
.recipient strong { margin-left: var(--space-xs); }
.wallet { gap: var(--space-12); }
.wallet strong { font-size: var(--font-xl); font-variant-numeric: tabular-nums; }
a, .feedback, .words span { color: var(--color-primary); }
a { text-decoration: none; }
a:hover { text-decoration: underline; }
.earn-hint { margin-bottom: var(--space-md); }
.manual-target small { text-align: start; }
.manual-target .el-input { max-width: 280px; }
.load-state, .error, .manual-target span { color: var(--el-color-danger); }
.skill-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 264px), 1fr));
  gap: var(--space-md);
  align-items: start;
}
.skill { min-width: 0; }
.symbol {
  width: var(--font-xl);
  height: var(--font-xl);
  color: var(--color-primary);
  padding: var(--space-sm);
  border-radius: var(--radius-md);
  background: color-mix(in srgb, var(--color-primary) 10%, transparent);
}
.stock {
  margin-left: auto;
  padding: var(--space-xs) var(--space-sm);
  border-radius: var(--radius-pill);
  font-size: var(--font-xs);
  background: var(--hover-bg);
}
.stocked { color: var(--color-primary); }
.description { margin: var(--space-12) 0; min-height: 3lh; }
.purchase { min-height: var(--space-xl); }
.order-check { display: grid; gap: var(--space-sm); }
.order-check summary { cursor: pointer; width: fit-content; color: var(--color-primary); }
.order-check details { font-size: var(--font-xs); overflow-wrap: anywhere; }
.order-check code { user-select: all; }
.order-check .el-button + .el-button { margin-left: 0; }
.confirmation { font-size: var(--font-sm); }
.feedback, .usage, .receipt { margin-top: var(--space-12); overflow-wrap: anywhere; }
.usage, .receipt {
  display: grid;
  gap: var(--space-sm);
  border-top: 1px solid var(--border-color);
  padding-top: var(--space-12);
}
small { font-size: var(--font-xs); text-align: center; }
.words { padding: 0; list-style: none; display: flex; gap: var(--space-sm); flex-wrap: wrap; }
.words li {
  background: var(--hover-bg);
  padding: var(--space-xs) var(--space-sm);
  border-radius: var(--radius-sm);
  color: var(--text-primary);
}
.words span { font-size: var(--font-xs); white-space: nowrap; }
@media (max-width: 640px) {
  .description { min-height: auto; }
  .manual-target .el-input { max-width: none; }
}
</style>
