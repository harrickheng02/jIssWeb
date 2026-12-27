import { defineStore } from 'pinia'
import { shallowRef } from 'vue'
import { useRouter } from 'vue-router'

type HomeAction = 'compose' | 'boards' | 'hot'

// 跨路由只传递本次操作，不写进 URL，避免后退或刷新时再次打开编辑器。
export const useHomeActions = defineStore('home-actions', () => {
  const router = useRouter()
  const pending = shallowRef<{ type: HomeAction } | null>(null)

  async function open(type: HomeAction) {
    const request = { type }
    pending.value = request
    if (router.currentRoute.value.name === 'home') return
    try {
      await router.push({ name: 'home' })
    } finally {
      // 导航取消时只清理本次操作，保留随后点击发起的新操作。
      if (pending.value === request && router.currentRoute.value.name !== 'home') pending.value = null
    }
  }

  return { pending, open }
})
