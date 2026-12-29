<script setup lang="ts">
import AuthorAiBadge from '@/components/forum/AuthorAiBadge.vue'
import { weeklyReturnLocation } from '@/utils/weeklyLinks'
import ForumEngagementButtons from '@/components/forum/ForumEngagementButtons.vue'
import { applyForumPostListPatch } from '@/utils/applyForumPostListPatch'
import { canEngagePost } from '@/composables/useForumPostEngagement'
import ForumRepliesLockedMark from '@/components/forum/ForumRepliesLockedMark.vue'
import InquiryStatus from '@/components/forum/InquiryStatus.vue'
import ForumPostGovernancePanel from '@/components/forum/ForumPostGovernancePanel.vue'
import { computed, defineAsyncComponent, nextTick, onMounted, onScopeDispose, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import { isReportId, myReportsRoute } from '@/utils/forumReportLinks'
import { formatForumMutedMessage } from '@/utils/forumMutedMessage'
import {
  createForumReply,
  deleteForumPost,
  deleteForumReply,
  getForumPost,
  listForumReplies,
  submitForumReport,
  updateForumReply,
  type ForumPostDetail,
  type ForumReply,
} from '@/api/clients'
import { forumScopeKey } from '@/utils/forumScope'
import { useAuthStore } from '@/stores/auth'
import { useForumBoards } from '@/composables/useForumBoards'
import { useForumComposeForm } from '@/composables/useForumComposeForm'
import {
  appendLocalReply,
  deleteLocalPost,
  deleteLocalReply,
  getLocalPost,
  isLocalContentId,
  isLocalPostId,
  listLocalRepliesForPost,
  localPostToDetail,
  localReplyToForumReply,
  mergeLocalRepliesIntoServerReplies,
  updateLocalReply,
} from '@/utils/forumLocalContent'
import { confirmDeleteModerationForumReply } from '@/utils/moderationForumConfirm'
import type { SkillTarget } from '@/composables/useSkillShop'

const SkillShopView = defineAsyncComponent(async () => (await import('./SkillShopView.vue')).default)
const skillTarget = ref<SkillTarget>()

const route = useRoute()
const router = useRouter()
const weeklyBack = computed(() => weeklyReturnLocation(route.query))
const auth = useAuthStore()

const post = ref<ForumPostDetail | null>(null)
const replies = ref<ForumReply[]>([])
const loading = ref(true)
const replyForm = ref<HTMLElement>()
const repliesLoaded = ref(false)
const hasPendingAnswer = computed(() => {
  const inquiry = post.value?.myInquiry
  return !!inquiry && replies.value.some(reply => reply.authorId === auth.sub && isPendingReply(reply)
    && !reply.localOnly && !isLocalContentId(reply.id)
    && Date.parse(reply.createdAtUtc) < Date.parse(inquiry.respondByUtc))
})

function focusReply() {
  replyForm.value?.querySelector('textarea')?.focus()
}

const replyBody = ref('')
const submitting = ref(false)
const highlightedReplyId = ref<string | null>(null)
const governancePanelRef = ref<InstanceType<typeof ForumPostGovernancePanel> | null>(null)
const deleteReplyBusyId = ref<string | null>(null)

const reportOpen = ref(false)
const reportTargetType = ref<'post' | 'reply'>('post')
const reportTargetId = ref('')
const reportReason = ref('')
// 请求按目标互斥，结果只属于提交时的那一次弹窗。
const reportDialogId = ref(0)
const pendingReports = reactive(new Set<string>())
const reportReceipts = reactive(new Map<string, string>())
const reportFollowup = ref<'duplicate' | 'uncertain'>()
const receiptKey = (type: 'post' | 'reply', id: string) => type + ':' + id
const reportKey = computed(() => receiptKey(reportTargetType.value, reportTargetId.value))
const reportSubmitting = computed(() => pendingReports.has(reportKey.value))
watch(() => auth.sessionVersion, () => {
  reportOpen.value = false
  reportReceipts.clear()
  resetReportDialog()
  skillTarget.value = undefined
}, { flush: 'sync' })

// ── Post / Reply self-delete ──────────────────────────────────────────────────
const deletingPost = ref(false)
const deletingReplyId = ref<string | null>(null)

// ── Reply inline edit ─────────────────────────────────────────────────────────
const editingReplyId = ref<string | null>(null)
const editReplyBody = ref('')
const editReplyBusy = ref(false)

// ── Post edit compose dialog ──────────────────────────────────────────────────
const { forumBoards, loadForumBoards } = useForumBoards()

const {
  composeOpen,
  composeTitle,
  composeBody,
  composeBoardId: _composeBoardId,
  composeTags,
  composeSubmitting,
  tagSuggestions,
  tagSuggestionsLoading,
  onTagSearch,
  onComposeTagsChange,
  openComposeDialogForEdit,
  submitCompose,
} = useForumComposeForm({
  getDefaultBoardId: () => forumBoards.value[0]?.id ?? 'general',
  onEditSuccess(updated) {
    if (!isCurrent() || !post.value || updated.id !== postId) return
    post.value = {
      ...post.value,
      state: updated.state ?? post.value.state,
      pendingReview: updated.pendingReview ?? (updated.state ?? post.value.state) === 'pending_review',
      title: updated.title,
      body: composeBody.value.trim(),
      tags: updated.tags,
      updatedAtUtc: updated.updatedAtUtc,
    }
  },
})

// App keys this view by post and session. A delayed confirmation must not retarget
// an action to whichever route or account happens to be active when it resolves.
const postId = String(route.params.id ?? '')
const visitor = auth.sub
const visitorVersion = auth.sessionVersion
const visitorScope = forumScopeKey(auth)
let disposed = false
let highlightTimer: number | undefined
onScopeDispose(() => {
  disposed = true
  window.clearTimeout(highlightTimer)
})
const isCurrent = () => !disposed && route.params.id === postId && auth.sub === visitor &&
  auth.isCurrentSession(visitorVersion) && forumScopeKey(auth) === visitorScope
const isAuthed = computed(() => Boolean(auth.token))
const canReport = computed(() => isAuthed.value && !isLocalPost && post.value &&
  post.value.state !== 'local' && post.value.state !== 'deleted')
const canModerate = computed(() => auth.canModerate)
const isPostAuthor = computed(() => Boolean(auth.sub && post.value && auth.sub === post.value.authorId))

const targetReplyId = computed(() => {
  const q = route.query.reply
  const raw = Array.isArray(q) ? q[0] : q
  if (typeof raw !== 'string') return null
  let t = raw.trim()
  if (!t.length) return null
  try {
    t = decodeURIComponent(t)
  } catch {
    /* keep t */
  }
  const out = t.trim()
  return out.length ? out : null
})

const REPLY_SECTION_ANCHOR_ID = 'post-detail-reply-section'

async function scrollToReplyQueryAnchor() {
  const tid = targetReplyId.value
  if (!tid) {
    highlightedReplyId.value = null
    return
  }

  const stillTargeted = () => isCurrent() && targetReplyId.value === tid
  function tryScrollIntoReply(): boolean {
    const el = document.getElementById(`reply-${tid}`)
    if (!el) return false
    highlightedReplyId.value = tid
    el.scrollIntoView({ behavior: 'smooth', block: 'center' })
    window.clearTimeout(highlightTimer)
    highlightTimer = window.setTimeout(() => {
      if (highlightedReplyId.value === tid) highlightedReplyId.value = null
    }, 2200)
    return true
  }

  const replyLikelyOnPage = replies.value.some((r) => r.id === tid)
  const maxAttempts = replyLikelyOnPage ? 12 : 1

  for (let i = 0; i < maxAttempts; i++) {
    if (!stillTargeted() || tryScrollIntoReply()) return
    await nextTick()
    await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()))
  }

  if (!stillTargeted()) return
  highlightedReplyId.value = null
  const replySection = document.getElementById(REPLY_SECTION_ANCHOR_ID)
  if (replySection) {
    replySection.scrollIntoView({ behavior: 'smooth', block: 'start' })
  } else {
    document.querySelector('.post-card')?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }
  ElMessage.info('未找到目标回复，已为你定位到帖子内容')
}

function formatRelativeTime(iso: string) {
  const d = new Date(iso)
  const diff = Date.now() - d.getTime()
  const m = Math.floor(diff / 60000)
  if (m < 1) return '刚刚'
  if (m < 60) return `${m} 分钟前`
  const h = Math.floor(m / 60)
  if (h < 24) return `${h} 小时前`
  const days = Math.floor(h / 24)
  if (days < 7) return `${days} 天前`
  return d.toLocaleDateString('zh-CN')
}

function shortAuthor(id: string) {
  return id.length <= 14 ? id : `${id.slice(0, 10)}…`
}

function forumAuthorLabel(displayName: string | undefined, authorId: string) {
  const n = displayName?.trim()
  if (n) return n
  return shortAuthor(authorId)
}

const isLocalPost = isLocalPostId(postId)

function canSelectAuthor(content: ForumPostDetail | ForumReply) {
  return !!auth.sub && !isLocalPost && post.value?.state === 'published' && !post.value.pendingReview &&
    content.state === 'published' && !content.pendingReview && !isLocalContentId(content.id) &&
    !!content.authorId && content.authorId !== auth.sub
}

function selectAuthor(content: ForumPostDetail | ForumReply) {
  if (!isCurrent() || !canSelectAuthor(content)) return
  skillTarget.value = { id: content.authorId, label: content.authorDisplayName?.trim() || '社区成员' }
}

async function load() {
  repliesLoaded.value = false
  loading.value = true
  post.value = null
  replies.value = []
  try {
    if (isLocalPost) {
      const sub = auth.sub
      if (!sub) {
        ElMessage.error('请先登录')
        return
      }
      const local = getLocalPost(sub, postId)
      if (!local) {
        ElMessage.error('加载失败')
        return
      }
      post.value = localPostToDetail(sub, local)
      replies.value = listLocalRepliesForPost(sub, postId).map((r) => localReplyToForumReply(r))
      repliesLoaded.value = true
    } else {
      const res = await getForumPost(postId)
      if (!isCurrent()) return
      if (!res.success || !res.data) {
        if (!weeklyBack.value) ElMessage.error(res.message ?? '加载失败')
        return
      }
      post.value = res.data
      try {
        const rr = await listForumReplies(postId)
        if (!isCurrent()) return
        if (rr.success && rr.data) {
          repliesLoaded.value = true
          replies.value = auth.sub
            ? mergeLocalRepliesIntoServerReplies(auth.sub, postId, rr.data)
            : rr.data
        }
      } catch {
        if (!isCurrent()) return
        replies.value = []
        ElMessage.warning('回复列表加载失败')
      }
    }
  } catch (e) {
    if (!isCurrent()) return
    if (!weeklyBack.value) ElMessage.error(e instanceof Error ? e.message : '加载失败')
    post.value = null
  } finally {
    loading.value = false
  }

  if (!post.value || !isCurrent()) return

  await nextTick()
  if (!isCurrent()) return
  const inquiry = post.value?.myInquiry
  if (route.hash === '#reply' && !targetReplyId.value && inquiry && isAuthed.value &&
    post.value?.state === 'published' && !post.value.repliesLocked && repliesLoaded.value &&
    !inquiry.responded && !hasPendingAnswer.value &&
    Date.parse(inquiry.respondByUtc) > Date.now() + (inquiry.clockOffsetMs ?? 0)) {
    focusReply()
  }
  await scrollToReplyQueryAnchor()
}

function isPendingReply(reply: ForumReply) {
  return reply.pendingReview || reply.state === 'pending_review'
}

function isPublicReply(reply?: ForumReply) {
  return Boolean(reply && !reply.localOnly && !isLocalContentId(reply.id) && !isPendingReply(reply)
    && (!reply.state || reply.state === 'published'))
}

// 详情列表还包含作者本地回复和待审回复，不能用它的长度覆盖服务端公开数。
function updateReplyCount(before?: ForumReply, after?: ForumReply) {
  if (!post.value) return
  const delta = Number(isPublicReply(after)) - Number(isPublicReply(before))
  if (delta) post.value.comments = Math.max(0, post.value.comments + delta)
}

function replaceReply(updated: ForumReply) {
  const before = replies.value.find(r => r.id === updated.id)
  if (!before) return
  updateReplyCount(before, updated)
  replies.value = replies.value.map(r => r.id === updated.id ? updated : r)
}

function removeReply(reply: ForumReply) {
  replies.value = replies.value.filter(r => r.id !== reply.id)
  if (isLocalPost && post.value) post.value.comments = replies.value.length
  else updateReplyCount(reply)
}

const acceptsReplies = computed(() => !!post.value && !post.value.repliesLocked &&
  !post.value.pendingReview && (!post.value.state || post.value.state === 'published'))

async function submitReply() {
  if (submitting.value || !isCurrent() || !acceptsReplies.value) return
  if (!isAuthed.value) {
    void router.push('/auth')
    return
  }
  const text = replyBody.value.trim()
  if (!text) {
    ElMessage.warning('请输入回复内容')
    return
  }
  submitting.value = true
  try {
    const sub = auth.sub
    if (!sub) {
      ElMessage.error('请先登录')
      return
    }

    if (isLocalPost) {
      appendLocalReply(sub, {
        postId,
        body: text,
        authorId: sub,
        authorDisplayName: post.value?.authorDisplayName,
      })
      replyBody.value = ''
      replies.value = listLocalRepliesForPost(sub, postId).map((r) => localReplyToForumReply(r))
      if (post.value) post.value = { ...post.value, comments: replies.value.length }
      return
    }

    const res = await createForumReply(postId, text)
    if (!isCurrent()) return
    if (!res.success) {
      ElMessage.error(res.code === 'FORUM_MUTED' ? formatForumMutedMessage(res) : (res.message ?? '回复失败'))
      return
    }
    replyBody.value = ''
    if (res.data?.localOnly) {
      const local = appendLocalReply(sub, {
        id: res.data.id,
        postId,
        body: text,
        authorId: sub,
        authorDisplayName: res.data.authorDisplayName,
      })
      replies.value.push(localReplyToForumReply(local))
    } else if (res.data) {
      updateReplyCount(undefined, res.data)
      if (post.value?.myInquiry && isPublicReply(res.data) && res.data.authorId === sub &&
          Date.parse(res.data.createdAtUtc) < Date.parse(post.value.myInquiry.respondByUtc)) {
        post.value.myInquiry.responded = true
      }
      replies.value.push(res.data)
    }
    // 编辑、删除会替换列表，较早发出的刷新不能覆盖之后确认的变更。
    const snapshot = replies.value
    try {
      const rr = await listForumReplies(postId)
      if (!isCurrent() || snapshot !== replies.value) return
      if (rr.success && rr.data) {
        repliesLoaded.value = true
        replies.value = mergeLocalRepliesIntoServerReplies(sub, postId, rr.data)
      }
    } catch {
      if (!isCurrent()) return
      ElMessage.warning('回复已提交，刷新回复列表失败')
    }
  } catch (e) {
    if (!isCurrent()) return
    ElMessage.error(e instanceof Error ? e.message : '回复失败')
  } finally {
    submitting.value = false
  }
}

function openReport(kind: 'post' | 'reply', targetId: string) {
  if (!isAuthed.value) {
    void router.push('/auth')
    return
  }
  if (!isCurrent() || !canReport.value || isLocalContentId(targetId)) return
  reportFollowup.value = undefined
  reportDialogId.value++
  reportTargetType.value = kind
  reportTargetId.value = targetId
  reportReason.value = ''
  reportOpen.value = true
}

function canReportReply(reply: ForumReply) {
  return reply.state !== 'deleted' && reply.state !== 'local' && !reply.localOnly && !isLocalContentId(reply.id)
}

async function submitReport() {
  const dialogId = reportDialogId.value
  const active = () => isCurrent() && reportOpen.value && dialogId === reportDialogId.value
  if (!active() || reportSubmitting.value || !canReport.value) return
  const targetType = reportTargetType.value
  const targetId = reportTargetId.value.trim()
  if (!targetId || isLocalContentId(targetId) || (targetType === 'post'
    ? post.value?.id !== targetId
    : !replies.value.some(r => r.id === targetId && canReportReply(r)))) {
    ElMessage.warning('举报目标无效')
    return
  }
  const key = reportKey.value
  const uncertain = () => {
    reportFollowup.value = 'uncertain'
    ElMessage.error('网络或服务异常，暂时无法确认举报结果，请先核对再重试')
  }
  reportFollowup.value = undefined
  pendingReports.add(key)
  try {
    const res = await submitForumReport({ targetType, targetId, reason: reportReason.value.trim() || undefined })
    if (!active()) return
    if (res.success || res.code === 'DUPLICATE_PENDING_REPORT') {
      if (isReportId(res.data?.id)) reportReceipts.set(key, res.data.id)
      else reportReceipts.delete(key)
    }
    if (res.success) {
      ElMessage.success('已提交举报，感谢你的反馈')
      reportOpen.value = false
    } else if (res.code === 'DUPLICATE_PENDING_REPORT') {
      reportFollowup.value = 'duplicate'
      ElMessage.error('待处理举报已存在')
    } else if (res.code === 'REQUEST_FAILED') {
      uncertain()
    } else {
      ElMessage.error(res.message || '提交失败')
    }
  } catch {
    if (active()) uncertain()
  } finally {
    pendingReports.delete(key)
  }
}

function onGovernancePostUpdated(patch: Partial<ForumPostDetail>) {
  if (!post.value) return
  post.value = { ...post.value, ...patch }
}

async function confirmDeleteReply(reply: ForumReply) {
  if (!canModerate.value) return
  const ok = await confirmDeleteModerationForumReply()
  if (!ok || !isCurrent()) return

  deleteReplyBusyId.value = reply.id
  try {
    // 走 /api/forum 直连 Model API；后端对版主会委派到软删逻辑
    const res = await deleteForumReply(postId, reply.id)
    if (!isCurrent()) return
    if (!res.success) {
      ElMessage.error(res.message ?? '删除失败')
      return
    }
    removeReply(reply)
    ElMessage.success('回复已删除')
    governancePanelRef.value?.refreshAuditIfOpen()
  } finally {
    deleteReplyBusyId.value = null
  }
}

function resetReportDialog() {
  reportFollowup.value = undefined
  reportReason.value = ''
  reportTargetId.value = ''
}

async function handleDeletePost() {
  const ok = await ElMessageBox.confirm('确定要删除这篇帖子吗？删除后其他人将无法查看。', '删除帖子', {
    confirmButtonText: '删除',
    cancelButtonText: '取消',
    type: 'warning',
  }).catch(() => false)
  if (!ok || !isCurrent()) return
  deletingPost.value = true
  try {
    if (isLocalPost) {
      const sub = auth.sub
      if (!sub) {
        ElMessage.error('请先登录')
        return
      }
      deleteLocalPost(sub, postId)
      ElMessage.success('帖子已删除')
      await router.push('/')
      return
    }
    const res = await deleteForumPost(postId)
    if (!isCurrent()) return
    if (!res.success) { ElMessage.error(res.message ?? '删除失败'); return }
    ElMessage.success('帖子已删除')
    await router.push('/')
  } catch (e) {
    if (!isCurrent()) return
    ElMessage.error(e instanceof Error ? e.message : '删除失败')
  } finally {
    deletingPost.value = false
  }
}

async function handleDeleteReply(reply: ForumReply) {
  const ok = await ElMessageBox.confirm('确定要删除这条回复吗？', '删除回复', {
    confirmButtonText: '删除',
    cancelButtonText: '取消',
    type: 'warning',
  }).catch(() => false)
  if (!ok || !isCurrent()) return
  deletingReplyId.value = reply.id
  try {
    if (isLocalContentId(reply.id)) {
      const sub = auth.sub
      if (!sub) {
        ElMessage.error('请先登录')
        return
      }
      deleteLocalReply(sub, reply.id)
      removeReply(reply)
      ElMessage.success('回复已删除')
      return
    }
    const res = await deleteForumReply(postId, reply.id)
    if (!isCurrent()) return
    if (!res.success) { ElMessage.error(res.message ?? '删除失败'); return }
    removeReply(reply)
    ElMessage.success('回复已删除')
  } catch (e) {
    if (!isCurrent()) return
    ElMessage.error(e instanceof Error ? e.message : '删除失败')
  } finally {
    deletingReplyId.value = null
  }
}

function handleEditPost() {
  if (composeSubmitting.value || !post.value) return
  openComposeDialogForEdit({
    id: post.value.id,
    title: post.value.title,
    body: post.value.body,
    tags: post.value.tags,
  })
}

function startEditReply(reply: ForumReply) {
  if (editReplyBusy.value) return
  editingReplyId.value = reply.id
  editReplyBody.value = reply.body
}

function cancelEditReply() {
  if (editReplyBusy.value) return
  editingReplyId.value = null
  editReplyBody.value = ''
}

async function saveEditReply(reply: ForumReply) {
  if (editReplyBusy.value || editingReplyId.value !== reply.id || !isCurrent()) return
  const newBody = editReplyBody.value.trim()
  if (!newBody) {
    ElMessage.warning('回复内容不能为空')
    return
  }
  editReplyBusy.value = true
  try {
    if (isLocalContentId(reply.id)) {
      const sub = auth.sub
      if (!sub) {
        ElMessage.error('请先登录')
        return
      }
      const updated = updateLocalReply(sub, reply.id, newBody)
      if (!updated) {
        ElMessage.error('编辑失败')
        return
      }
      replaceReply(localReplyToForumReply(updated))
      editingReplyId.value = null
      editReplyBody.value = ''
      ElMessage.success('回复已更新')
      return
    }
    const res = await updateForumReply(postId, reply.id, { body: newBody })
    if (!isCurrent()) return
    if (!res.success || !res.data) {
      ElMessage.error(res.message ?? '编辑失败')
      return
    }
    replaceReply(res.data)
    editingReplyId.value = null
    editReplyBody.value = ''
    ElMessage.success('回复已更新')
  } catch (e) {
    if (!isCurrent()) return
    ElMessage.error(e instanceof Error ? e.message : '编辑失败')
  } finally {
    editReplyBusy.value = false
  }
}

onMounted(() => {
  void loadForumBoards()
  void load()
})
watch(
  () => route.query.reply,
  async () => {
    if (!isCurrent() || loading.value) return
    if (!post.value || post.value.id !== postId) return
    await nextTick()
    if (!targetReplyId.value) {
      highlightedReplyId.value = null
      return
    }
    await scrollToReplyQueryAnchor()
  },
)
</script>

<template>
  <div class="post-detail">
    <div class="post-detail__inner">
      <el-button v-if="weeklyBack" class="back" text type="primary" @click="router.replace(weeklyBack)">← 返回周报</el-button>
      <el-button v-else class="back" text type="primary" @click="router.push('/')">← 返回首页</el-button>

      <el-skeleton v-if="loading" :rows="8" animated />

      <template v-else-if="post">
        <el-card shadow="never" class="post-card">
          <div class="post-topline">
            <div class="post-topline-left">
              <el-tag size="small" effect="plain">{{ post.board }}</el-tag>
              <el-tag v-if="post.isSticky" size="small" type="warning" effect="plain">置顶</el-tag>
              <el-tag v-if="post.isFeatured" size="small" type="success" effect="plain">精华</el-tag>
              <ForumRepliesLockedMark v-if="post.repliesLocked" :size="18" />
            </div>
            <div class="post-topline-right">
              <span class="post-time">{{ formatRelativeTime(post.publishedAtUtc) }}</span>
              <template v-if="isPostAuthor && post.state !== 'deleted'">
                <el-button type="primary" link size="small" :disabled="composeSubmitting" @click="handleEditPost">编辑</el-button>
                <el-button
                  type="danger"
                  link
                  size="small"
                  :loading="deletingPost"
                  @click="handleDeletePost"
                >
                  删除
                </el-button>
              </template>
            </div>
          </div>
          <h1 class="post-title">{{ post.title }}</h1>
          <div class="post-meta">
            <div class="post-author">
              <span class="author">{{ forumAuthorLabel(post.authorDisplayName, post.authorId) }}</span>
              <AuthorAiBadge v-if="canEngagePost(post)" :key="post.authorId" :author-id="post.authorId" inline />
            </div>
            <div class="post-meta-right">
              <span v-if="post.updatedAtUtc" class="post-edited">已编辑 {{ formatRelativeTime(post.updatedAtUtc) }}</span>
              <div class="tag-list">
                <el-tag v-for="tag in post.tags" :key="tag" size="small">{{ tag }}</el-tag>
              </div>
            </div>
          </div>
          <div v-if="post.state === 'deleted' && post.deletedBySub === auth.sub" class="post-deleted-banner">
            <span>该帖子已被你删除，其他人无法查看。</span>
          </div>
          <div v-if="post.pendingReview || post.state === 'pending_review'" class="post-pending-banner">
            <span>该内容正在人工复审中，仅你本人与版主可见。</span>
          </div>
          <div class="post-body">{{ post.body }}</div>
          <InquiryStatus
            v-if="post.myInquiry && isAuthed" :inquiry="post.myInquiry" :locked="post.repliesLocked"
            :pending="hasPendingAnswer" :unavailable="!repliesLoaded" @reply="focusReply"
          />
          <div class="post-stats">
            <ForumEngagementButtons
              v-if="canEngagePost(post)"
              :post="post"
              detail
              @patch-post="applyForumPostListPatch([post], $event)"
            />
            <span v-else class="stat-text">赞 {{ post.likes }}</span>
            <span class="stat-text">评 {{ post.comments }}</span>
            <span class="stat-text">看 {{ post.views }}</span>
          </div>

          <div v-if="canReport" class="report-bar">
            <el-button v-if="canSelectAuthor(post)" type="primary" link @click="selectAuthor(post)">侦探技能</el-button>
            <el-button type="primary" link @click="openReport('post', post.id)">举报帖子</el-button>
            <RouterLink
              v-if="reportReceipts.get(receiptKey('post', post.id))" class="report-progress"
              :to="myReportsRoute('all', 1, reportReceipts.get(receiptKey('post', post.id)))"
            >查看举报进度</RouterLink>
          </div>

          <ForumPostGovernancePanel
            v-if="!isLocalPost"
            ref="governancePanelRef"
            :post-id="post.id"
            :post-snapshot="post"
            @post-updated="onGovernancePostUpdated"
          />
        </el-card>

        <div :id="REPLY_SECTION_ANCHOR_ID" class="post-detail__reply-anchor">
        <el-card shadow="never" class="reply-card">
          <template #header>回复</template>
          <div
            v-for="r in replies"
            :id="`reply-${r.id}`"
            :key="r.id"
            class="reply-row"
            :class="{ 'reply-row--highlight': highlightedReplyId === r.id }"
          >
            <div class="reply-meta">
              <span class="reply-author">{{ forumAuthorLabel(r.authorDisplayName, r.authorId) }}</span>
              <div class="reply-meta-right">
                <el-tag v-if="isPendingReply(r)" size="small" type="warning">待审</el-tag>
                <span v-if="r.updatedAtUtc" class="reply-edited">已编辑</span>
                <span class="reply-time">{{ formatRelativeTime(r.createdAtUtc) }}</span>
              </div>
            </div>

            <template v-if="editingReplyId === r.id">
              <el-input
                v-model="editReplyBody"
                :readonly="editReplyBusy"
                type="textarea"
                :rows="4"
                placeholder="编辑回复内容…"
                class="reply-edit-input"
              />
              <div class="reply-edit-actions">
                <el-button type="primary" size="small" :loading="editReplyBusy" @click="saveEditReply(r)">保存</el-button>
                <el-button size="small" :disabled="editReplyBusy" @click="cancelEditReply">取消</el-button>
              </div>
            </template>
            <p v-else class="reply-body">{{ r.body }}</p>

            <div class="reply-actions" role="group" aria-label="本条回复的操作">
              <div v-if="auth.sub && auth.sub === r.authorId && editingReplyId !== r.id" class="reply-self-actions">
                <el-button type="primary" link size="small" :disabled="editReplyBusy" @click="startEditReply(r)">编辑</el-button>
                <el-button type="danger" link size="small" :loading="deletingReplyId === r.id" @click="handleDeleteReply(r)">删除</el-button>
              </div>
              <div v-if="canModerate && auth.sub !== r.authorId" class="reply-mod">
                <el-button
                  type="danger"
                  link
                  size="small"
                  :loading="deleteReplyBusyId === r.id"
                  @click="confirmDeleteReply(r)"
                >
                  删除
                </el-button>
              </div>
              <el-button v-if="canSelectAuthor(r)" type="primary" link size="small" @click="selectAuthor(r)">
                侦探技能
              </el-button>
              <div v-if="canReport && canReportReply(r)" class="reply-report">
                <el-button type="primary" link size="small" @click="openReport('reply', r.id)">举报</el-button>
                <RouterLink
                  v-if="reportReceipts.get(receiptKey('reply', r.id))" class="report-progress"
                  :to="myReportsRoute('all', 1, reportReceipts.get(receiptKey('reply', r.id)))"
                >查看举报进度</RouterLink>
              </div>
            </div>
          </div>
          <div v-if="!replies.length" class="empty">暂无回复</div>

          <div v-if="post.repliesLocked" class="reply-locked-hint">本帖已由版主锁定，暂不可发表新回复。</div>

          <template v-else-if="acceptsReplies">
            <div v-if="isAuthed" ref="replyForm" class="reply-form">
              <el-input v-model="replyBody" type="textarea" :rows="4" placeholder="写回复…" />
              <el-button type="primary" class="reply-submit" :loading="submitting" @click="submitReply">
                发表回复
              </el-button>
            </div>
            <el-button v-else type="primary" plain @click="router.push('/auth')">登录后回复</el-button>
          </template>
        </el-card>
        </div>
      </template>
      <div v-else-if="weeklyBack" class="forum-card" role="status">
        这篇帖子暂时无法查看。请返回周报，查看本期可阅读的自白。
      </div>
    </div>

    <!-- 帖子编辑对话框 -->
    <el-dialog
      v-if="skillTarget"
      :model-value="true"
      title="侦探技能"
      width="min(960px, calc(100% - var(--space-xl)))"
      top="6vh"
      destroy-on-close
      @close="skillTarget = undefined"
    >
      <SkillShopView :target="skillTarget" />
    </el-dialog>

    <el-dialog v-model="composeOpen" title="编辑帖子" width="520px" destroy-on-close>
      <el-form label-position="top" :disabled="composeSubmitting">
        <el-form-item label="标题">
          <el-input v-model="composeTitle" maxlength="200" show-word-limit />
        </el-form-item>
        <el-form-item label="正文">
          <el-input v-model="composeBody" type="textarea" :rows="8" maxlength="20000" show-word-limit />
        </el-form-item>
        <el-form-item label="板块">
          <div class="compose-board-readonly">{{ post?.board ?? '—' }}</div>
          <p class="compose-field-hint">已发布后不可更换板块</p>
        </el-form-item>
        <el-form-item label="标签">
          <el-select
            v-model="composeTags"
            class="compose-board-select compose-tags-select"
            multiple
            remote
            filterable
            allow-create
            default-first-option
            :remote-method="onTagSearch"
            :loading="tagSuggestionsLoading"
            :reserve-keyword="false"
            placeholder="可选，最多 10 个"
            @change="onComposeTagsChange"
          >
            <el-option v-for="t in tagSuggestions" :key="t" :label="t" :value="t" />
          </el-select>
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="composeOpen = false">取消</el-button>
        <el-button type="primary" :loading="composeSubmitting" @click="submitCompose">保存</el-button>
      </template>
    </el-dialog>

    <el-dialog
      :key="reportDialogId"
      v-model="reportOpen"
      title="举报"
      width="min(480px, calc(100% - var(--space-xl)))"
      destroy-on-close
      @closed="resetReportDialog"
    >
      <p class="report-dialog__hint">
        {{ reportTargetType === 'post' ? '你将举报该主题帖。' : '你将举报该条回复。' }}
      </p>
      <el-input
        v-model="reportReason"
        type="textarea"
        :rows="4"
        maxlength="500"
        show-word-limit
        placeholder="可选：补充说明（滥用、骚扰、违法内容等）"
      />
      <p v-if="reportFollowup" class="report-dialog__followup" role="status">
        <template v-if="reportFollowup === 'duplicate' && reportReceipts.has(reportKey)">
          之前提交的举报仍在处理，本次说明未提交。
          <RouterLink :to="myReportsRoute('all', 1, reportReceipts.get(reportKey))">查看原举报</RouterLink>
        </template>
        <template v-else>
          {{ reportFollowup === 'duplicate' ? '之前提交的举报仍在处理。' : '提交结果尚未确认，请先核对记录再决定是否重试。' }}
          <RouterLink
            :to="myReportsRoute()" target="_blank" rel="noopener"
            title="在新标签页核对，当前说明会保留"
          >去我的举报核对</RouterLink>
        </template>
      </p>
      <template #footer>
        <el-button @click="reportOpen = false">取消</el-button>
        <el-button type="primary" :loading="reportSubmitting" @click="submitReport">提交</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.post-detail {
  min-height: 100%;
  background: var(--bg-main);
  color: var(--text-primary);
}

.post-detail__inner {
  max-width: var(--container-max);
  margin: 0 auto;
  padding: var(--space-lg) var(--space-md);
  display: flex;
  flex-direction: column;
  gap: var(--space-md);
}

.post-detail__reply-anchor {
  scroll-margin-top: 4.5rem;
}

.back {
  align-self: flex-start;
}

.post-card,
.reply-card {
  border-radius: var(--radius-lg);
}

.post-topline {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: var(--space-12);
}

.post-topline-left {
  display: inline-flex;
  align-items: center;
  gap: var(--space-sm);
  min-width: 0;
}

.post-topline-right {
  display: inline-flex;
  align-items: center;
  gap: var(--space-sm);
}

.post-time {
  color: var(--text-secondary);
  font-size: var(--font-xs);
}

.post-pending-banner {
  margin: var(--space-12) 0;
  padding: var(--space-12) var(--space-16);
  border-radius: var(--radius-md);
  background: var(--el-color-warning-light-9);
  color: var(--el-color-warning-dark-2);
  font-size: var(--font-sm);
  line-height: var(--line-height);
}

.post-title {
  margin: var(--space-md) 0;
  font-size: var(--font-xxl);
  font-weight: 700;
  line-height: 1.4;
}

.post-meta {
  display: flex;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: var(--space-12);
  align-items: center;
}

.post-author,
.post-meta-right {
  display: flex;
  align-items: center;
  gap: var(--space-sm);
  flex-wrap: wrap;
}

.post-author { min-width: 0; overflow-wrap: anywhere; }

.author {
  color: var(--color-primary);
  font-size: var(--font-sm);
}

.post-edited {
  color: var(--text-secondary);
  font-size: var(--font-xs);
}

.tag-list {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-sm);
}

.post-body {
  margin-top: var(--space-lg);
  font-size: var(--font-md);
  line-height: var(--line-height);
  white-space: pre-wrap;
}

.post-stats {
  flex-wrap: wrap;
  align-items: center;
  margin-top: var(--space-lg);
  display: flex;
  gap: var(--space-md);
}

.stat-text {
  color: var(--text-secondary);
  font-size: var(--font-sm);
}

.post-deleted-banner {
  display: flex;
  align-items: center;
  gap: var(--space-md);
  margin-top: var(--space-md);
  padding: var(--space-md);
  border-radius: var(--radius-lg);
  background: color-mix(in srgb, var(--color-danger, #f56c6c) 10%, transparent);
  color: var(--color-danger, #f56c6c);
  font-size: var(--font-sm);
}

.report-bar {
  margin-top: var(--space-md);
}

.report-bar, .reply-report {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-sm) var(--space-12);
}

.report-bar .el-button + .el-button { margin-left: 0; }

.report-progress, .report-dialog__followup a {
  display: inline-flex;
  align-items: center;
  min-height: 2rem;
  color: var(--color-primary);
  font-size: var(--font-sm);
  text-decoration: none;
}
.report-progress:hover, .report-dialog__followup a:hover { text-decoration: underline; }
.report-dialog__followup { margin: var(--space-sm) 0 0; color: var(--text-secondary); line-height: var(--line-height); }

.report-dialog__hint {
  margin: 0 0 var(--space-md);
  font-size: var(--font-sm);
  color: var(--text-secondary);
  line-height: var(--line-height);
}

.reply-row {
  scroll-margin-top: 4.5rem;
  scroll-margin-bottom: var(--space-md);
  margin-bottom: var(--space-md);
  padding: var(--space-md);
  border: 1px solid var(--border-color);
  border-radius: var(--radius-lg);
  background: var(--bg-card);
}

.reply-row:last-of-type {
  margin-bottom: 0;
}

.reply-meta {
  display: flex;
  justify-content: space-between;
  align-items: baseline;
  gap: var(--space-md);
  min-width: 0;
  font-size: var(--font-xs);
  color: var(--text-secondary);
}

.reply-meta-right {
  display: inline-flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  align-items: baseline;
  gap: var(--space-sm);
}

.reply-author {
  color: var(--color-primary);
  font-weight: 500;
  font-size: var(--font-sm);
}

.reply-edited {
  font-size: var(--font-xs);
  color: var(--text-secondary);
}

.reply-row--highlight {
  border-color: color-mix(in srgb, var(--color-primary) 35%, var(--border-color));
  background: color-mix(in srgb, var(--color-primary) 8%, var(--bg-card));
  box-shadow: 0 0 0 1px color-mix(in srgb, var(--color-primary) 20%, transparent);
}

.reply-body {
  margin: var(--space-sm) 0 0;
  font-size: var(--font-sm);
  line-height: var(--line-height);
  white-space: pre-wrap;
}

.reply-edit-input {
  margin-top: var(--space-sm);
}

.reply-edit-actions {
  margin-top: var(--space-sm);
  display: flex;
  gap: var(--space-sm);
}

.reply-actions {
  margin-top: var(--space-md);
  padding-top: var(--space-sm);
  border-top: 1px solid var(--border-color-subtle, var(--border-color));
  display: flex;
  align-items: center;
  gap: var(--space-md);
  flex-wrap: wrap;
}

.reply-report {
  margin-top: 0;
}

.reply-locked-hint {
  margin-top: var(--space-md);
  padding: var(--space-md);
  border-radius: var(--radius-lg);
  background: color-mix(in srgb, var(--color-warning) 12%, transparent);
  color: var(--text-secondary);
  font-size: var(--font-sm);
  line-height: var(--line-height);
}

.mod-panel__actions .el-button {
  margin-inline-start: 0;
}

.empty {
  color: var(--text-secondary);
  font-size: var(--font-sm);
}

.reply-form {
  margin-top: var(--space-md);
  display: flex;
  flex-direction: column;
  gap: var(--space-md);
}

.reply-submit {
  align-self: flex-start;
}

.compose-board-readonly {
  font-size: var(--font-size-base);
  color: var(--text-primary);
}

.compose-field-hint {
  margin: var(--space-xs) 0 0;
  font-size: var(--font-size-sm);
  color: var(--text-secondary);
}

.compose-board-select {
  width: 100%;
}

.compose-tags-select {
  width: 100%;
}
</style>
