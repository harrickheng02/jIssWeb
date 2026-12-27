import { defineStore } from 'pinia'
import { shallowRef, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useAuthStore } from '@/stores/auth'

type HomeAction = 'compose' | 'boards' | 'hot'

// 跨路由只传递本次操作，不写进 URL，避免后退或刷新时再次打开编辑器。
export const useHomeActions = defineStore('home-actions', () => {
  const router = useRouter()
  const auth = useAuthStore()
  const pending = shallowRef<{ type: HomeAction } | null>(null)

  watch(() => auth.sessionVersion, () => {
    if (pending.value?.type === 'compose') pending.value = null
  }, { flush: 'sync' })

  async function open(type: HomeAction) {
    const version = auth.sessionVersion
    function apply() {
      if (type !== 'compose' || auth.isCurrentSession(version)) pending.value = { type }
    }
    if (router.currentRoute.value.name === 'home') return apply()

    // 同一个首页地址也可能来自另一条导航。历史记录只存一次性编号，
    // 仅在对应导航成功后、首页初始化前交付动作。
    const homeActionId = crypto.getRandomValues(new Uint32Array(2)).join('-')
    const off = router.afterEach((to, _, failure) => {
      if (!failure && to.name === 'home' && router.options.history.state.homeActionId === homeActionId) apply()
    })
    try {
      await router.push({ name: 'home', state: { homeActionId } })
    } finally {
      off()
    }
  }

  return { pending, open }
})
