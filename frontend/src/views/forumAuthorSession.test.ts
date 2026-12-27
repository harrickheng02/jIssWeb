import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, effectScope, h, nextTick, ref } from 'vue'
import { createPinia, disposePinia, setActivePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import { useDraftUiStore } from '@/stores/draftUi'
import { useForumComposeForm } from '@/composables/useForumComposeForm'
import { useForumHomeFeed } from '@/composables/useForumHomeFeed'
import { listLocalPosts, persistLocalPostFromCreate } from '@/utils/forumLocalContent'
import MeDraftsView from './me/MeDraftsView.vue'

const { api, push, confirm, message } = vi.hoisted(() => ({
  api: {
    getForumInit: vi.fn(), listForumPosts: vi.fn(), getForumTagSuggest: vi.fn(), getForumBoards: vi.fn(),
    createForumPost: vi.fn(), updateForumPost: vi.fn(), getForumPost: vi.fn(),
    getMyDrafts: vi.fn(), createDraft: vi.fn(), updateDraft: vi.fn(), publishDraft: vi.fn(), deleteDraft: vi.fn(),
  },
  push: vi.fn(), confirm: vi.fn(),
  message: { error: vi.fn(), warning: vi.fn(), success: vi.fn() },
}))
vi.mock('@/api/clients', () => api)
vi.mock('vue-router', () => ({ useRouter: () => ({ push }), useRoute: () => ({ path: '/', query: {} }) }))
vi.mock('element-plus', () => ({ ElMessage: message, ElMessageBox: { confirm } }))

const ok = (data: unknown) => ({ success: true, data })
const token = (sub: string) => 'x.' + btoa(JSON.stringify({ sub })) + '.sig'
const draft = { id: 'old', title: 'A 的草稿', body: '正文', tags: ['a'], boardId: 'tech' }
const page = { items: [{ id: 'server', publishedAtUtc: '2020-01-01' }], totalCount: 1 }
const local = ok({ id: 'local:new', localOnly: true })
let pinia: ReturnType<typeof createPinia>
let auth: ReturnType<typeof useAuthStore>
let scope: ReturnType<typeof effectScope>
let app: ReturnType<typeof createApp> | undefined

function delay(mock: ReturnType<typeof vi.fn>) {
  let finish!: (data?: unknown) => void
  mock.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  return finish
}

beforeEach(() => {
  pinia = createPinia()
  setActivePinia(pinia)
  scope = effectScope()
  auth = useAuthStore()
  auth.applyAuthSession(token('a'))
  api.getForumInit.mockResolvedValue(ok({ posts: page }))
  api.listForumPosts.mockResolvedValue(ok(page))
  api.getForumTagSuggest.mockResolvedValue(ok([]))
  api.getForumBoards.mockResolvedValue(ok([{ id: 'tech', title: '技术' }]))
  api.getMyDrafts.mockResolvedValue(ok({ items: [draft], totalCount: 1 }))
  api.updateDraft.mockResolvedValue(ok(draft))
  api.publishDraft.mockResolvedValue(ok(draft))
})
afterEach(() => {
  app?.unmount()
  app = undefined
  scope.stop()
  disposePinia(pinia)
  localStorage.clear()
  sessionStorage.clear()
  vi.resetAllMocks()
})

function compose() {
  const hooks = { onDraftSaved: vi.fn(), onEditSuccess: vi.fn(), fetchPosts: vi.fn() }
  const form = scope.run(() => useForumComposeForm({ getDefaultBoardId: () => 'general', ...hooks }))!
  form.openComposeDialog()
  form.composeTitle.value = draft.title
  form.composeBody.value = draft.body
  return { ...form, ...hooks }
}

describe('作者本地内容与会话', () => {
  it('切换和退出后立即移除原作者的帖子，保留本机历史与服务端计数', async () => {
    for (const sub of ['a', 'b']) {
      persistLocalPostFromCreate(sub, { ...draft, id: 'local:' + sub, authorId: sub, board: '技术' })
    }
    const feed = scope.run(() => useForumHomeFeed(ref('all'), ref('latest')))!
    const ids = () => feed.postList.value.map(p => p.id)
    await nextTick()
    expect(ids()).toEqual(['local:a', 'server'])
    auth.applyAuthSession(token('a') + '2', true)
    expect(ids()).toEqual(['local:a', 'server'])
    auth.applyAuthSession(token('b'))
    expect(ids()).not.toContain('local:a')
    await nextTick()
    await nextTick()
    expect(ids()).toEqual(['local:b', 'server'])
    expect(feed.totalCount.value).toBe(1)
    auth.clearAuth()
    expect(ids()).not.toContain('local:b')
    await nextTick()
    await nextTick()
    expect(ids()).toEqual(['server'])
    expect(listLocalPosts('a')).toHaveLength(1)
  })

  it('旧会话的首屏回包不覆盖新会话的帖子与初始化数据', async () => {
    const finish = delay(api.getForumInit)
    const feed = scope.run(() => useForumHomeFeed(ref('all'), ref('latest')))!
    auth.applyAuthSession(token('b'))
    await nextTick()
    await nextTick()
    finish(ok({ posts: { items: [], totalCount: 0 }, warnings: ['old'] }))
    await nextTick()
    expect(feed.postList.value).toEqual(page.items)
    expect(feed.initWarnings.value).toEqual([])
  })

  it('换号后不将迟到的本地帖子写入任何账号或关闭新表单', async () => {
    const finish = delay(api.createForumPost)
    const form = compose()
    const posting = form.submitCompose()
    auth.applyAuthSession(token('b'))
    form.openComposeDialog()
    form.composeTitle.value = 'B 的帖子'
    finish(local)
    await posting
    expect(listLocalPosts('b')).toEqual([])
    expect(listLocalPosts('a')).toEqual([])
    expect(form.composeOpen.value).toBe(true)
    expect(form.composeTitle.value).toBe('B 的帖子')
    expect(form.fetchPosts).not.toHaveBeenCalled()
    expect(push).not.toHaveBeenCalled()
    expect(message.success).not.toHaveBeenCalled()
  })

  it('同一作者续期保留编辑状态，正常提交本地帖子', async () => {
    const finish = delay(api.createForumPost)
    const form = compose()
    const posting = form.submitCompose()
    auth.applyAuthSession(token('a') + '2', true)
    expect(form.composeOpen.value).toBe(true)
    expect(form.composeBody.value).toBe(draft.body)
    finish(local)
    await posting
    expect(listLocalPosts('a')[0]?.authorId).toBe('a')
    expect(push).toHaveBeenCalledWith({ name: 'post-detail', params: { id: 'local:new' } })
  })

  it('退出立即清空草稿与提交状态，旧更新完成后不再发布', async () => {
    const finish = delay(api.updateDraft)
    const form = compose()
    form.openComposeDialogForDraftEdit(draft)
    const posting = form.submitCompose()
    auth.clearAuth()
    expect(form.composeOpen.value).toBe(false)
    expect(form.composeSubmitting.value).toBe(false)
    expect(form.mode.value).toBe('create')
    expect(form.editTargetId.value).toBeNull()
    expect(form.composeTitle.value + form.composeBody.value).toBe('')
    expect(form.composeTags.value).toEqual([])
    finish(ok(draft))
    await posting
    expect(api.publishDraft).not.toHaveBeenCalled()
  })

  it('其他标签页切换账号而通知未到时，不继续发布旧草稿', async () => {
    const finish = delay(api.updateDraft)
    const form = compose()
    form.openComposeDialogForDraftEdit(draft)
    const posting = form.submitCompose()
    localStorage.setItem('jissweb.session.generation', 'new')
    finish(ok(draft))
    await posting
    expect(api.publishDraft).not.toHaveBeenCalled()
  })

  it('旧草稿保存与标签建议不污染新会话，也不触发徽标请求', async () => {
    const tags = delay(api.getForumTagSuggest)
    const finish = delay(api.createDraft)
    const form = compose()
    const saving = form.saveDraft()
    auth.applyAuthSession(token('b'))
    form.openComposeDialog()
    tags(ok(['old']))
    finish(ok(draft))
    await saving
    expect(form.editTargetId.value).toBeNull()
    expect(form.tagSuggestions.value).toEqual([])
    expect(form.onDraftSaved).not.toHaveBeenCalled()
    expect(api.getMyDrafts).not.toHaveBeenCalled()
  })

  it('旧编辑错误不覆盖新编辑提交状态', async () => {
    const finish = delay(api.updateForumPost)
    const form = compose()
    form.openComposeDialogForEdit(draft)
    const oldEdit = form.submitCompose()
    auth.applyAuthSession(token('b'))
    form.openComposeDialogForEdit({ ...draft, id: 'new' })
    const done = delay(api.updateForumPost)
    const newEdit = form.submitCompose()
    finish({ success: false, message: 'old' })
    await oldEdit
    expect(form.composeSubmitting.value).toBe(true)
    expect(message.error).not.toHaveBeenCalled()
    done(ok({ id: 'new' }))
    await newEdit
    expect(form.onEditSuccess).toHaveBeenCalledExactlyOnceWith({ id: 'new' })
  })

  it('草稿已经送出发布时换号，迟到的成功不关闭新表单或跳转', async () => {
    const finish = delay(api.publishDraft)
    const form = compose()
    form.openComposeDialogForDraftEdit(draft)
    const posting = form.submitCompose()
    await nextTick()
    expect(api.publishDraft).toHaveBeenCalledWith('old')
    auth.applyAuthSession(token('b'))
    form.openComposeDialog()
    finish(ok(draft))
    await posting
    expect(form.composeOpen.value).toBe(true)
    expect(form.onDraftSaved).not.toHaveBeenCalled()
    expect(push).not.toHaveBeenCalled()
  })

  it('发布成功后刷新列表期间换号不自动跳转', async () => {
    api.createForumPost.mockResolvedValue(ok({ id: 'post' }))
    const form = compose()
    const finish = delay(form.fetchPosts)
    const posting = form.submitCompose()
    await nextTick()
    expect(form.fetchPosts).toHaveBeenCalledOnce()
    auth.applyAuthSession(token('b'))
    finish()
    await posting
    expect(push).not.toHaveBeenCalled()
  })

  it('草稿徽标在换号时立即清零，旧结果不覆盖新值或已读状态', async () => {
    const ui = useDraftUiStore()
    await ui.refreshBadgeFromServer()
    expect(ui.badgeCount).toBe(1)
    const finish = delay(api.getMyDrafts)
    const refreshing = ui.refreshBadgeFromServer()
    auth.applyAuthSession(token('b'))
    expect(ui.badgeCount).toBe(0)
    await ui.refreshBadgeFromServer()
    finish(ok({ totalCount: 5 }))
    await refreshing
    expect(ui.badgeCount).toBe(1)
    const latest = ui.refreshBadgeFromServer()
    ui.clearBadge()
    await latest
    expect(ui.badgeCount).toBe(0)
  })
})

function mountDrafts() {
  const root = document.createElement('div')
  app = createApp(MeDraftsView).use(pinia)
  for (const name of ['el-card', 'el-button', 'el-tag']) {
    app.component(name, (_, { slots }) => h(name === 'el-button' ? 'button' : 'div', slots.default?.()))
  }
  for (const name of ['el-skeleton', 'el-form', 'el-form-item', 'el-input', 'el-select', 'el-option']) {
    app.component(name, () => null)
  }
  app.component('el-dialog', props => props.modelValue ? h('dialog') : null)
  app.mount(root)
  return root
}

describe('我的草稿页面', () => {
  it('旧草稿列表迟到不显示原作者标题，退出后不重新查询', async () => {
    const finish = delay(api.getMyDrafts)
    const root = mountDrafts()
    api.getMyDrafts.mockResolvedValue(ok({ items: [{ ...draft, title: 'B 的草稿' }], totalCount: 1 }))
    auth.applyAuthSession(token('b'))
    await nextTick()
    finish(ok({ items: [draft], totalCount: 1 }))
    await nextTick()
    await nextTick()
    expect(root.querySelector('.draft-title')?.textContent).toBe('B 的草稿')
    auth.clearAuth()
    await nextTick()
    expect(root.querySelector('.draft-title')).toBeNull()
    expect(api.getMyDrafts).toHaveBeenCalledTimes(2)
  })

  it.each([false, true])('详情请求跨会话时禁止重新打开草稿，续期=%s', async renewal => {
    const finish = delay(api.getForumPost)
    const root = mountDrafts()
    await nextTick()
    await nextTick()
    root.querySelector<HTMLElement>('.draft-title')!.click()
    auth.applyAuthSession(token(renewal ? 'a' : 'b') + '2', renewal)
    finish(ok(draft))
    await nextTick()
    await nextTick()
    await nextTick()
    expect(api.getForumPost).toHaveBeenCalledWith('old')
    expect(!!root.querySelector('dialog')).toBe(renewal)
  })

  it.each([
    ['发布', false, api.publishDraft],
    ['删除', false, api.deleteDraft],
    ['发布', true, api.publishDraft],
    ['删除', true, api.deleteDraft],
  ] as const)('%s期间换号不继续旧草稿操作，已发请求=%s', async (label, sent, action) => {
    const finish = delay(sent ? action : confirm)
    const root = mountDrafts()
    await nextTick()
    await nextTick()
    const buttons = root.querySelectorAll<HTMLButtonElement>('.draft-actions button')
    Array.from(buttons).find(b => b.textContent?.trim() === label)!.click()
    await nextTick()
    expect(confirm).toHaveBeenCalledOnce()
    expect(action).toHaveBeenCalledTimes(sent ? 1 : 0)
    auth.applyAuthSession(token('b'))
    finish(ok(draft))
    await nextTick()
    await nextTick()
    expect(action).toHaveBeenCalledTimes(sent ? 1 : 0)
    expect(message.success).not.toHaveBeenCalled()
    expect(push).not.toHaveBeenCalled()
    expect(api.getMyDrafts).toHaveBeenCalledTimes(2)
  })
})

it('同一作者连续搜索标签只展示最后一次结果，旧请求不提前结束加载', async () => {
  const first = delay(api.getForumTagSuggest)
  const { tagSuggestions, tagSuggestionsLoading, onTagSearch } = compose()
  const second = delay(api.getForumTagSuggest)
  const pending = onTagSearch('最新')
  first(ok(['过期']))
  await nextTick()
  expect(tagSuggestionsLoading.value).toBe(true)
  expect(tagSuggestions.value).toEqual([])
  second(ok(['当前']))
  await pending
  expect(tagSuggestions.value).toEqual(['当前'])
  expect(tagSuggestionsLoading.value).toBe(false)
})
