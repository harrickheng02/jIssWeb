import { ref, watch } from 'vue'
import { useAuthStore } from '@/stores/auth'
import { getMyDrafts, deleteDraft, publishDraft, getForumPost, type ForumPostListItem, type ForumPostDetail } from '@/api/clients'

/**
 * 我的草稿列表及操作 composable。
 * MeDraftsView 通过此接口访问草稿 API，不直接调用 api/clients。
 */
export function useMeDrafts(pageSize = 10) {
  const page = ref(1)
  const auth = useAuthStore()
  const loading = ref(false)
  const error = ref<string | null>(null)
  const items = ref<ForumPostListItem[]>([])
  const totalCount = ref(0)
  const totalPages = ref(1)
  let listRequest = 0

  watch(() => auth.sessionVersion, () => {
    page.value = 1
    items.value = []
    totalCount.value = 0
    totalPages.value = 1
    loading.value = false
    error.value = null
  }, { flush: 'sync' })

  async function fetchDrafts() {
    const version = auth.sessionVersion
    if (!auth.sub || !auth.isCurrentSession(version)) return
    const request = ++listRequest
    const current = () => request === listRequest && auth.isCurrentSession(version)
    loading.value = true
    error.value = null
    try {
      let res = await getMyDrafts(page.value, pageSize)
      if (!current()) return
      if (!res.success || !res.data) {
        error.value = res.message ?? '加载失败'
        return
      }
      // 删除末页最后一项后，服务端保留请求页码。最多补查一次。
      const last = Math.max(1, Math.ceil(res.data.totalCount / pageSize))
      if (!res.data.items.length && page.value > last) {
        page.value = last
        if (res.data.totalCount > 0) {
          res = await getMyDrafts(last, pageSize)
          if (!current()) return
          if (!res.success || !res.data) {
            error.value = res.message ?? '加载失败'
            return
          }
        }
      }
      if (!res.data.totalCount) page.value = 1
      items.value = res.data.items
      totalCount.value = res.data.totalCount
      totalPages.value = Math.max(1, Math.ceil(res.data.totalCount / pageSize))
    } catch (e) {
      if (current()) error.value = e instanceof Error ? e.message : '网络异常'
    } finally {
      if (current()) loading.value = false
    }
  }

  async function fetchDraftDetail(draftId: string): Promise<{ success: true; data: ForumPostDetail } | { success: false; message: string }> {
    try {
      const res = await getForumPost(draftId)
      if (!res.success || !res.data) {
        return { success: false, message: res.message ?? '加载草稿失败' }
      }
      return { success: true, data: res.data }
    } catch (e) {
      return { success: false, message: e instanceof Error ? e.message : '加载草稿失败' }
    }
  }

  async function removeDraft(draftId: string) {
    try {
      const res = await deleteDraft(draftId)
      if (!res.success) {
        return { success: false as const, message: (res as { message?: string }).message ?? '删除失败' }
      }
      return { success: true as const }
    } catch (e) {
      return { success: false as const, message: e instanceof Error ? e.message : '删除失败' }
    }
  }

  async function submitPublish(draftId: string) {
    try {
      const res = await publishDraft(draftId)
      if (!res.success) {
        return { success: false as const, message: (res as { message?: string }).message ?? '发布失败' }
      }
      return { success: true as const }
    } catch (e) {
      return { success: false as const, message: e instanceof Error ? e.message : '发布失败' }
    }
  }

  return {
    page,
    loading,
    error,
    items,
    totalCount,
    totalPages,
    fetchDrafts,
    fetchDraftDetail,
    removeDraft,
    submitPublish,
  }
}
