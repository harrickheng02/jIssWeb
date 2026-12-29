import { computed, onScopeDispose, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import {
  type ForumPostListItem,
  type ForumPostListPatch,
  favoriteForumPost,
  likeForumPost,
  unfavoriteForumPost,
  unlikeForumPost,
} from '@/api/clients'
import { useAuthStore } from '@/stores/auth'
import { isLocalPostId } from '@/utils/forumLocalContent'

export function canEngagePost(post: ForumPostListItem) {
  return post.state === 'published' && !post.pendingReview && !isLocalPostId(post.id)
}

export function useForumPostEngagement(
  post: () => ForumPostListItem,
  emitPatch: (patch: ForumPostListPatch) => void,
  onFavoriteRemoved: () => void,
  onUnauthenticated: () => void,
) {
  const auth = useAuthStore()

  // 乐观状态仅属于当前按钮，不写到列表里。失败时去掉预览即可恢复最新服务端值。
  function operation(kind: 'like' | 'favorite') {
    const like = kind === 'like'
    const busy = ref(false)
    const preview = ref<{ active: boolean; count: number }>()
    const display = computed(() => preview.value ?? {
      active: Boolean(like ? post().likedByMe : post().favoritedByMe),
      count: (like ? post().likes : post().favoriteCount) ?? 0,
    })
    let sequence = 0
    let timer: ReturnType<typeof setTimeout> | undefined

    function reset() {
      sequence++
      clearTimeout(timer)
      preview.value = undefined
      busy.value = false
    }
    watch([() => auth.sessionVersion, () => post().id, () => canEngagePost(post())], reset, { flush: 'sync' })
    onScopeDispose(reset)

    async function toggle() {
      const row = post()
      if (busy.value || !canEngagePost(row) || !auth.isCurrentSession(auth.sessionVersion)) return
      if (!auth.token) {
        onUnauthenticated()
        return
      }
      const version = auth.sessionVersion
      const ticket = ++sequence
      const id = row.id
      const current = () => sequence === ticket && auth.isCurrentSession(version) && post().id === id
      const desired = !display.value.active
      const request = like
        ? (desired ? likeForumPost : unlikeForumPost)
        : (desired ? favoriteForumPost : unfavoriteForumPost)

      busy.value = true
      preview.value = { active: desired, count: Math.max(0, display.value.count + (desired ? 1 : -1)) }
      try {
        const { success, data } = await request(id)
        if (!current()) return
        const total = like ? data?.likeCount : data?.favoriteCount
        if (!success || data?.postId !== id || (like ? data.likedByMe : data.favoritedByMe) !== desired ||
            total === undefined || !Number.isSafeInteger(total) || total < 0) {
          throw new Error('Unexpected engagement response')
        }
        // 两项操作可以并行，整份回执可能包含另一项较早的结果。
        emitPatch(like ? { id, likedByMe: desired, likes: total } : { id, favoritedByMe: desired, favoriteCount: total })
        if (!like && !desired) onFavoriteRemoved()
      } catch {
        if (current()) ElMessage.error('操作未成功，请重试')
      } finally {
        if (current()) {
          preview.value = undefined
          timer = setTimeout(reset, 250)
        }
      }
    }
    return { display, busy, toggle }
  }

  const like = operation('like')
  const favorite = operation('favorite')
  return {
    liked: like.display,
    saved: favorite.display,
    busyLike: like.busy,
    busyFavorite: favorite.busy,
    toggleLike: like.toggle,
    toggleFavorite: favorite.toggle,
  }
}
