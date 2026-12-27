import { ref } from 'vue'
import { getForumPopularTags } from '@/api/clients'

export function useForumPopularTags(getBoardId: () => string | undefined) {
  const popularTags = ref<string[]>([])
  const popularTagsLoading = ref(false)
  const popularTagsError = ref<string | null>(null)

  let latestRequest = 0

  function initPopularTags(tags: string[]) {
    if (!latestRequest) popularTags.value = tags
  }

  async function loadPopularTags(limit = 24) {
    const request = ++latestRequest
    popularTagsLoading.value = true
    popularTagsError.value = null
    try {
      const res = await getForumPopularTags(getBoardId(), limit)
      if (request !== latestRequest) return
      if (!res.success || !res.data) {
        popularTags.value = []
        popularTagsError.value = res.message ?? '加载失败'
        return
      }
      popularTags.value = res.data
    } catch (e) {
      if (request !== latestRequest) return
      popularTags.value = []
      popularTagsError.value = e instanceof Error ? e.message : '网络异常，请稍后重试'
    } finally {
      if (request === latestRequest) popularTagsLoading.value = false
    }
  }

  return { popularTags, popularTagsLoading, popularTagsError, initPopularTags, loadPopularTags }
}
