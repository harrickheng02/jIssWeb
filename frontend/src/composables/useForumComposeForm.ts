import { getCurrentScope, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import {
  createForumPost,
  createDraft,
  updateForumPost,
  updateDraft,
  publishDraft,
  getForumTagSuggest,
  type ForumPostListItem,
} from '@/api/clients'
import { formatForumMutedMessage } from '@/utils/forumMutedMessage'
import { persistLocalPostFromCreate, isLocalPostId, updateLocalPost } from '@/utils/forumLocalContent'
import { useDraftUiStore } from '@/stores/draftUi'
import { useAuthStore } from '@/stores/auth'

const maxComposeTags = 10

type ComposeMode = 'create' | 'edit' | 'draft-edit'

export function useForumComposeForm(opts: {
  getDefaultBoardId: () => string
  getBoardTitle?: (boardId: string) => string
  fetchPosts?: () => Promise<void>
  onEditSuccess?: (updated: ForumPostListItem) => void
  onDraftSaved?: (draftId: string) => void
}) {
  const router = useRouter()
  const route = useRoute()
  const draftUi = useDraftUiStore()
  const auth = useAuthStore()
  const scope = getCurrentScope()
  // 换页后不再由已销毁的编辑器发起下一次写入或导航。
  const current = (version: number) => scope?.active !== false && auth.isCurrentSession(version)
  const composeOpen = ref(false)
  const composeTitle = ref('')
  const composeBody = ref('')
  const composeBoardId = ref('general')
  const composeTags = ref<string[]>([])
  const composeSubmitting = ref(false)
  const composeSavingDraft = ref(false)

  const mode = ref<ComposeMode>('create')
  const editTargetId = ref<string | null>(null)

  const tagSuggestions = ref<string[]>([])
  const tagSuggestionsLoading = ref(false)
  let tagRequest = 0

  watch(() => auth.sessionVersion, () => {
    composeOpen.value = false
    composeSubmitting.value = false
    composeSavingDraft.value = false
    tagSuggestionsLoading.value = false
    resetForm()
  }, { flush: 'sync' })

  async function onTagSearch(q: string) {
    const version = auth.sessionVersion
    if (!current(version)) return
    const request = ++tagRequest
    tagSuggestionsLoading.value = true
    try {
      const res = await getForumTagSuggest(q || undefined, 50)
      if (request === tagRequest && current(version) && res.success && res.data) {
        tagSuggestions.value = res.data
      }
    } catch {
      // ignore
    } finally {
      if (request === tagRequest && current(version)) tagSuggestionsLoading.value = false
    }
  }

  function onComposeTagsChange(val: string[]) {
    let capped = false
    const next = val.slice(0, maxComposeTags)
    if (val.length > maxComposeTags) {
      capped = true
    }
    if (capped) ElMessage.warning(`最多 ${maxComposeTags} 个标签`)
    composeTags.value = next
  }

  function resetForm() {
    mode.value = 'create'
    editTargetId.value = null
    composeTitle.value = ''
    composeBody.value = ''
    composeBoardId.value = 'general'
    composeTags.value = []
    tagSuggestions.value = []
  }

  function openComposeDialog() {
    resetForm()
    composeBoardId.value = opts.getDefaultBoardId()
    composeOpen.value = true
    void onTagSearch('')
  }

  function openComposeDialogForEdit(post: {
    id: string
    title: string
    body: string
    tags?: string[]
    boardId?: string
  }) {
    mode.value = 'edit'
    editTargetId.value = post.id
    composeTitle.value = post.title
    composeBody.value = post.body
    composeBoardId.value = post.boardId ?? opts.getDefaultBoardId()
    composeTags.value = post.tags ? [...post.tags] : []
    tagSuggestions.value = []
    composeOpen.value = true
    void onTagSearch('')
  }

  function openComposeDialogForDraftEdit(draft: {
    id: string
    title?: string
    body?: string
    tags?: string[]
    boardId?: string
  }) {
    mode.value = 'draft-edit'
    editTargetId.value = draft.id
    composeTitle.value = draft.title ?? ''
    composeBody.value = draft.body ?? ''
    composeBoardId.value = draft.boardId ?? opts.getDefaultBoardId()
    composeTags.value = draft.tags ? [...draft.tags] : []
    tagSuggestions.value = []
    composeOpen.value = true
    void onTagSearch('')
  }

  async function submitCompose() {
    if (composeSubmitting.value || composeSavingDraft.value) return
    const version = auth.sessionVersion
    if (!current(version)) return
    const title = composeTitle.value.trim()
    const body = composeBody.value.trim()

    if (mode.value === 'edit') {
      const targetId = editTargetId.value
      if (!targetId) return
      composeSubmitting.value = true
      try {
        const tags = composeTags.value.length ? [...composeTags.value] : []
        if (isLocalPostId(targetId)) {
          const sub = auth.sub
          if (!sub) {
            ElMessage.error('请先登录')
            return
          }
          const updated = updateLocalPost(sub, targetId, { title, body, tags })
          if (!updated) {
            ElMessage.error('编辑失败')
            return
          }
          composeOpen.value = false
          ElMessage.success('帖子已更新')
          opts.onEditSuccess?.({
            id: updated.id,
            title: updated.title,
            excerpt: updated.excerpt,
            authorId: updated.authorId,
            publishedAtUtc: updated.createdAtUtc,
            board: updated.board,
            tags: updated.tags,
            likes: 0,
            comments: 0,
            views: 0,
            state: 'published',
          })
          return
        }
        const res = await updateForumPost(targetId, { title, body, tags })
        if (!current(version)) return
        if (!res.success || !res.data) {
          ElMessage.error(res.message ?? '编辑失败')
          return
        }
        composeOpen.value = false
        ElMessage.success('帖子已更新')
        opts.onEditSuccess?.(res.data)
      } catch (e) {
        if (current(version)) ElMessage.error(e instanceof Error ? e.message : '编辑失败')
      } finally {
        if (current(version)) composeSubmitting.value = false
      }
      return
    }

    if (mode.value === 'draft-edit') {
      const targetId = editTargetId.value
      if (!targetId) return
      if (!title) {
        ElMessage.warning('请填写标题')
        return
      }
      if (!body) {
        ElMessage.warning('请填写正文')
        return
      }
      composeSubmitting.value = true
      try {
        const tags = composeTags.value.length ? [...composeTags.value] : undefined
        const updateRes = await updateDraft(targetId, { title, body, boardId: composeBoardId.value, tags })
        if (!current(version)) return
        if (!updateRes.success) {
          ElMessage.error(updateRes.message ?? '保存草稿失败')
          return
        }
        const pubRes = await publishDraft(targetId)
        if (!current(version)) return
        if (!pubRes.success) {
          ElMessage.error(pubRes.message ?? '发布失败')
          return
        }
        composeOpen.value = false
        ElMessage.success('草稿已发布')
        opts.onDraftSaved?.(targetId)
        void router.push({ name: 'post-detail', params: { id: targetId } })
      } catch (e) {
        if (current(version)) ElMessage.error(e instanceof Error ? e.message : '发布失败')
      } finally {
        if (current(version)) composeSubmitting.value = false
      }
      return
    }

    // create mode
    if (!title || !body) {
      ElMessage.warning('请填写标题与正文')
      return
    }
    composeSubmitting.value = true
    try {
      const tags = composeTags.value.length ? [...composeTags.value] : undefined
      const sub = auth.sub
      const boardId = composeBoardId.value
      const res = await createForumPost({ title, body, boardId, tags })
      if (!current(version)) return
      if (!res.success || !res.data?.id) {
        ElMessage.error(res.code === 'FORUM_MUTED' ? formatForumMutedMessage(res) : (res.message ?? '发帖失败'))
        return
      }
      if (res.data.localOnly) {
        if (!sub) {
          ElMessage.error('请先登录')
          return
        }
        persistLocalPostFromCreate(sub, {
          id: res.data.id,
          title,
          body,
          boardId,
          board: opts.getBoardTitle?.(boardId) ?? boardId,
          tags: tags ?? [],
          authorId: sub,
          authorDisplayName: res.data.authorDisplayName,
        })
      }
      composeOpen.value = false
      ElMessage.success('已发布')
      await opts.fetchPosts?.()
      if (!current(version)) return
      void router.push({ name: 'post-detail', params: { id: res.data.id } })
    } catch (e) {
      if (current(version)) ElMessage.error(e instanceof Error ? e.message : '发帖失败')
    } finally {
      if (current(version)) composeSubmitting.value = false
    }
  }

  async function saveDraft() {
    if (composeSubmitting.value || composeSavingDraft.value) return
    const version = auth.sessionVersion
    if (!current(version)) return
    const title = composeTitle.value.trim()
    const body = composeBody.value.trim()
    if (!title) {
      ElMessage.warning('请填写标题后再保存草稿')
      return
    }
    const tags = composeTags.value.length ? [...composeTags.value] : undefined
    composeSavingDraft.value = true
    try {
      if (mode.value === 'draft-edit' && editTargetId.value) {
        const res = await updateDraft(editTargetId.value, { title, body, boardId: composeBoardId.value, tags })
        if (!current(version)) return
        if (!res.success) {
          ElMessage.error(res.message ?? '保存草稿失败')
          return
        }
        ElMessage.success('草稿已更新')
        opts.onDraftSaved?.(editTargetId.value)
        if (!route.path.startsWith('/me/drafts')) void draftUi.refreshBadgeFromServer()
      } else {
        const res = await createDraft({ title, body, boardId: composeBoardId.value, tags })
        if (!current(version)) return
        if (!res.success || !res.data?.id) {
          ElMessage.error(res.message ?? '保存草稿失败')
          return
        }
        mode.value = 'draft-edit'
        editTargetId.value = res.data.id
        ElMessage.success('草稿已保存')
        opts.onDraftSaved?.(res.data.id)
        if (!route.path.startsWith('/me/drafts')) void draftUi.refreshBadgeFromServer()
      }
    } catch (e) {
      if (current(version)) ElMessage.error(e instanceof Error ? e.message : '保存草稿失败')
    } finally {
      if (current(version)) composeSavingDraft.value = false
    }
  }

  return {
    composeOpen,
    composeTitle,
    composeBody,
    composeBoardId,
    composeTags,
    composeSubmitting,
    composeSavingDraft,
    mode,
    editTargetId,
    tagSuggestions,
    tagSuggestionsLoading,
    onTagSearch,
    onComposeTagsChange,
    openComposeDialog,
    openComposeDialogForEdit,
    openComposeDialogForDraftEdit,
    submitCompose,
    saveDraft,
  }
}
