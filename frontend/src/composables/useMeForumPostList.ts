import type { ForumPostListItem, ForumPostListPatch } from '@/api/clients'
import { usePersonalContentPage } from '@/composables/usePersonalContentPage'

type PostListSource = Parameters<typeof usePersonalContentPage<ForumPostListItem>>

export function useMeForumPostList(request: PostListSource[0], mergeLocal?: PostListSource[1]) {
  // 刷新期间已经确认的互动比这次读取更新，只合并仍在当前页的条目。
  const confirmed = new Map<string, ForumPostListPatch>()
  const page = usePersonalContentPage<ForumPostListItem>(async (...args) => {
    confirmed.clear()
    const result = await request(...args)
    if (!result.data || !confirmed.size) return result
    const items = result.data.items.map(row => ({ ...row, ...confirmed.get(row.id) }))
    return { ...result, data: { ...result.data, items } }
  }, mergeLocal)

  function applyPostListPatch(patch: ForumPostListPatch) {
    if (page.status.value.loading) {
      confirmed.set(patch.id, { ...confirmed.get(patch.id), ...patch })
    }
    page.items.value = page.items.value.map(row => row.id === patch.id ? { ...row, ...patch } : row)
  }

  return { ...page, applyPostListPatch }
}
