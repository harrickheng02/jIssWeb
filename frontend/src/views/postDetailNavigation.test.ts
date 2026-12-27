import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, disposePinia } from 'pinia'
import { createApp, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter } from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import { saveLocalPost } from '@/utils/forumLocalContent'
import App from '@/App.vue'
import PostDetailView from './PostDetailView.vue'

vi.mock('@/components/layout/AppHeader.vue', () => ({ default: () => null }))
vi.mock('@/components/layout/AppFooter.vue', () => ({ default: () => null }))
vi.mock('@/components/legal/LegalDialogs.vue', () => ({ default: () => null }))
vi.mock('@/components/forum/ForumPostGovernancePanel.vue', () => ({
  default: {
    props: ['postId'],
    methods: { refreshAuditIfOpen: vi.fn() },
    setup: (props: { postId: string }) => () => h('span', { class: 'target' }, props.postId),
  },
}))
const { ElMessage, ElMessageBox, getForumPost, listForumReplies, createForumReply, submitForumReport, updateForumPost, updateForumReply, deleteForumReply, deleteForumPost } = vi.hoisted(() => ({
  ElMessageBox: { confirm: vi.fn() },
  ElMessage: { error: vi.fn(), warning: vi.fn(), success: vi.fn(), info: vi.fn() },
  getForumPost: vi.fn(), listForumReplies: vi.fn(), createForumReply: vi.fn(), submitForumReport: vi.fn(), deleteForumPost: vi.fn(),
  updateForumPost: vi.fn(), updateForumReply: vi.fn(), deleteForumReply: vi.fn(),
}))
vi.mock('element-plus', () => ({ ElMessageBox, ElMessage }))
vi.mock('@/api/clients', () => ({
  getForumPost, listForumReplies, createForumReply, submitForumReport, updateForumPost, updateForumReply, deleteForumReply, deleteForumPost,
  getForumTagSuggest: async () => ({ success: true, data: [] }),
  getForumBoards: async () => ({ success: true, data: [{ id: 'general' }] }),
}))

const post = (id: string) => ({
  success: true,
  data: { id, title: '帖子' + id, authorId: 'author', board: 'general', body: id, tags: [], comments: 1 },
})
const replies = (id: string) => ({
  success: true, data: [{ id, authorId: 'author', body: '回复' + id, createdAtUtc: '2026-01-01T00:00:00Z' }],
})
const token = (sub: string, forumRole = 'member') => 'header.' + btoa(JSON.stringify({ sub, forumRole })) + '.sig'
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))

function deferred() {
  let resolve!: (value: unknown) => void
  let reject!: (reason: unknown) => void
  const promise = new Promise((yes, no) => { resolve = yes; reject = no })
  return { promise, resolve, reject }
}

beforeEach(() => {
  getForumPost.mockImplementation(post)
  listForumReplies.mockImplementation(replies)
})

let cleanup: (() => void) | undefined
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  vi.resetAllMocks()
})

async function visit(moderator = false) {
  sessionStorage.clear()
  localStorage.clear()
  const app = createApp(App)
  const pinia = createPinia()
  app.use(pinia)
  const auth = useAuthStore()
  auth.applyAuthSession(moderator ? token('mod', 'moderator') : token('author'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: { render: () => null } },
      { path: '/posts/:id', name: 'post-detail', component: PostDetailView },
    ],
  })
  await router.push('/posts/A')
  app.use(router)
  for (const name of ['el-skeleton', 'el-option', 'el-select']) {
    app.component(name, () => null)
  }
  app.component('el-dialog', ({ modelValue }, { slots }) => modelValue
    ? h('section', { role: 'dialog' }, [slots.default?.(), slots.footer?.()])
    : null)
  for (const name of ['el-tag', 'el-button', 'el-card', 'el-form', 'el-form-item']) {
    app.component(name, (_, { slots }) => h(name === 'el-button' ? 'button' : 'div', slots.default?.()))
  }
  app.component('el-input', ({ modelValue, maxlength }, { emit }) => h('input', { maxlength,
    value: modelValue, onInput: (e: Event) => emit('update:modelValue', (e.target as HTMLInputElement).value),
  }))
  const root = document.createElement('div')
  app.mount(root)
  cleanup = () => { app.unmount(); disposePinia(pinia) }
  const go = async (id: string) => { await router.push('/posts/' + id); await flush() }
  await flush()
  const write = async () => {
    const input = root.querySelector('input')!
    input.value = '原帖草稿'
    input.dispatchEvent(new Event('input'))
    await nextTick()
  }
  const check = (id: string) => {
    expect(root.querySelector('h1')?.textContent).toBe('帖子' + id)
    expect(root.querySelector('.target')?.textContent).toBe(id)
    expect(root.querySelector('.reply-row')?.textContent).toContain('回复' + id)
  }
  return { root, auth, router, go, write, check }
}

describe('详情和治理目标跟随当前访问', () => {
  it.each([
    ['post', true], ['post', false], ['reply', true], ['reply', false],
  ] as const)('旧 %s 的迟到返回（失败 %s）不能改变当前帖子', async (stage, fail) => {
    const pending = deferred()
    const endpoint = stage === 'post' ? getForumPost : listForumReplies
    endpoint.mockReturnValueOnce(pending.promise)
    const { go, check } = await visit()
    await go('B')
    check('B')
    if (fail) pending.reject(new Error('旧帖失败'))
    else pending.resolve(stage === 'post' ? post('A') : replies('A'))
    await flush()
    check('B')
    expect(listForumReplies).toHaveBeenCalledTimes(stage === 'post' ? 1 : 2)
    expect(ElMessage.error).not.toHaveBeenCalled()
    expect(ElMessage.warning).not.toHaveBeenCalled()
  })

  it('不同帖子不共用草稿，同帖改变查询参数不重载', async () => {
    const { root, go, write } = await visit()
    await write()
    await go('A?reply=')
    expect(root.querySelector('input')?.value).toBe('原帖草稿')
    expect(getForumPost).toHaveBeenCalledTimes(1)
    await go('B')
    expect(root.querySelector('input')?.value).toBe('')
  })

  it.each(['post', 'account'] as const)('切换 %s 后不再执行旧的删除确认', async change => {
    const confirm = deferred()
    ElMessageBox.confirm.mockReturnValueOnce(confirm.promise)
    const { root, auth, go } = await visit()
    root.querySelectorAll<HTMLButtonElement>('.post-topline-right button')[1].click()
    expect(ElMessageBox.confirm).toHaveBeenCalledOnce()
    if (change === 'post') await go('B')
    else auth.applyAuthSession(token('another'))
    confirm.resolve('confirm')
    await flush()
    expect(deleteForumPost).not.toHaveBeenCalled()
  })

  it('旧的删帖请求完成不得跳走', async () => {
    ElMessageBox.confirm.mockResolvedValue('confirm')
    const deletion = deferred()
    deleteForumPost.mockReturnValueOnce(deletion.promise)
    const { root, router, go } = await visit()
    root.querySelectorAll<HTMLButtonElement>('.post-topline-right button')[1].click()
    await flush()
    expect(deleteForumPost).toHaveBeenCalledWith('A')
    await go('B')
    deletion.resolve({ success: true })
    await flush()
    expect(router.currentRoute.value.path).toBe('/posts/B')
  })

  it('旧帖发回复成功不会重载新帖回复或清空新输入', async () => {
    const creation = deferred()
    createForumReply.mockReturnValueOnce(creation.promise)
    const { root, go, write, check } = await visit()
    await write()
    root.querySelector<HTMLButtonElement>('.reply-submit')!.click()
    expect(createForumReply).toHaveBeenCalledWith('A', '原帖草稿')
    await go('B')
    await write()
    creation.resolve({ success: true })
    await flush()
    check('B')
    expect(root.querySelector('input')?.value).toBe('原帖草稿')
    expect(listForumReplies).toHaveBeenCalledTimes(2)
  })
})

const conflict = { success: false, code: 'CONTENT_CHANGED', message: '内容已发生变化，请刷新后重试' }
function click(root: HTMLElement, selector: string) {
  root.querySelector<HTMLButtonElement>(selector)!.click()
}

async function typeInto(root: HTMLElement, selector: string, text: string) {
  const input = root.querySelector<HTMLInputElement>(selector)!
  input.value = text
  input.dispatchEvent(new Event('input'))
  await nextTick()
}

describe('详情页的编辑与删除冲突', () => {
  it('帖子保存冲突保留标题、正文和原帖', async () => {
    updateForumPost.mockResolvedValueOnce(conflict)
    const { root, check } = await visit()
    click(root, '.post-topline-right button')
    await nextTick()
    await typeInto(root, '[role=dialog] input', '新标题')
    await typeInto(root, '[role=dialog] [maxlength="20000"]', '新正文')
    click(root, '[role=dialog] button:last-child')
    await flush()
    expect(ElMessage.error).toHaveBeenCalledWith(conflict.message)
    expect(ElMessage.success).not.toHaveBeenCalled()
    expect([...root.querySelectorAll<HTMLInputElement>('[role=dialog] input')].map(x => x.value))
      .toEqual(['新标题', '新正文'])
    check('A')
  })

  it('关闭保存中的帖子弹窗后不能重开另一份编辑让迟到回包覆盖输入', async () => {
    const pending = deferred()
    updateForumPost.mockReturnValueOnce(pending.promise)
    const { root } = await visit()
    click(root, '.post-topline-right button')
    await nextTick()
    click(root, '[role=dialog] button:last-child')
    await nextTick()
    click(root, '[role=dialog] button')
    await nextTick()
    click(root, '.post-topline-right button')
    await nextTick()
    expect(root.querySelector('[role=dialog]')).toBeNull()
    pending.resolve(conflict)
    await flush()
    click(root, '.post-topline-right button')
    await nextTick()
    expect(root.querySelector('[role=dialog]')).not.toBeNull()
  })

  it('保存中的回复不能被另一条编辑或取消替换，续期后的冲突保留原输入并允许重试', async () => {
    listForumReplies.mockReturnValueOnce({ success: true, data: [...replies('A').data, ...replies('B').data] })
    const pending = deferred()
    updateForumReply.mockReturnValueOnce(pending.promise)
    const { root, auth } = await visit()
    click(root, '#reply-A .reply-self-actions button')
    await nextTick()
    await typeInto(root, '.reply-edit-input', '回复修订')
    click(root, '.reply-edit-actions button')
    await nextTick()
    click(root, '.reply-edit-actions button:last-child')
    click(root, '#reply-B .reply-self-actions button')
    auth.applyAuthSession(token('author'), true)
    pending.resolve(conflict)
    await flush()
    expect(ElMessage.error).toHaveBeenCalledWith(conflict.message)
    expect(ElMessage.success).not.toHaveBeenCalled()
    expect(root.querySelector<HTMLInputElement>('#reply-A .reply-edit-input')?.value).toBe('回复修订')
    expect(root.querySelector('#reply-B .reply-body')?.textContent).toBe('回复B')
    updateForumReply.mockResolvedValueOnce({ success: true, data: { ...replies('A').data[0], body: '回复修订' } })
    click(root, '.reply-edit-actions button')
    await flush()
    expect(updateForumReply).toHaveBeenCalledTimes(2)
    expect(root.querySelector('#reply-A .reply-body')?.textContent).toBe('回复修订')
  })

  it.each([
    ['作者删帖', '.post-topline-right button:last-child', deleteForumPost],
    ['作者删回复', '.reply-self-actions button:last-child', deleteForumReply],
    ['版主删回复', '.reply-mod button', deleteForumReply],
  ] as const)('%s遇到冲突保留帖子、回复和评论数，过期响应不提示', async (label, selector, remove) => {
    const busy = { success: false, code: 'TARGET_BUSY', message: '目标正在处理中，请稍后重试' }
    ElMessageBox.confirm.mockResolvedValue('confirm')
    remove.mockResolvedValueOnce(busy)
    const { root, check, router } = await visit(label === '版主删回复')
    click(root, selector)
    await flush()
    expect(ElMessage.error).toHaveBeenCalledWith(busy.message)
    expect(ElMessage.success).not.toHaveBeenCalled()
    check('A')
    expect(root.querySelector('.post-stats')?.textContent).toContain('评 1')
    expect(router.currentRoute.value.path).toBe('/posts/A')

    const pending = deferred()
    remove.mockReturnValueOnce(pending.promise)
    click(root, selector)
    await flush()
    expect(remove).toHaveBeenCalledTimes(2)
    localStorage.setItem('jissweb.session.generation', 'another-tab')
    pending.resolve(conflict)
    await flush()
    expect(ElMessage.error).toHaveBeenCalledTimes(1)
  })

  it.each(['换号', '同账号重新登录', '跨标签页切换'])('%s后旧回复编辑冲突不提示', async change => {
    const pending = deferred()
    updateForumReply.mockReturnValueOnce(pending.promise)
    const { root, auth } = await visit()
    click(root, '.reply-self-actions button')
    await nextTick()
    click(root, '.reply-edit-actions button')
    expect(updateForumReply).toHaveBeenCalledOnce()
    if (change === '跨标签页切换') localStorage.setItem('jissweb.session.generation', 'another-tab')
    else auth.applyAuthSession(token(change === '换号' ? 'other' : 'author'))
    pending.resolve(conflict)
    await flush()
    expect(ElMessage.error).not.toHaveBeenCalled()
  })
})

function comments(root: HTMLElement) {
  return root.querySelectorAll('.post-stats .stat-text')[1].textContent
}

const pendingReply = { ...replies('R').data[0], pendingReview: true }
const publishedReply = { ...replies('R').data[0], state: 'published' }

describe('公开评论数与待审回复', () => {
  it.each([
    [pendingReply, '评 1', true],
    [publishedReply, '评 2', false],
  ] as const)('提交后按公开状态计数 %#', async (reply, expected, pending) => {
    const { root, write } = await visit()
    createForumReply.mockResolvedValueOnce({ success: true, data: reply })
    listForumReplies.mockResolvedValueOnce({ success: true, data: [...replies('A').data, reply] })
    await write()
    click(root, '.reply-submit')
    await flush()
    expect(comments(root)).toBe(expected)
    expect(root.querySelector('#reply-R')?.textContent?.includes('待审')).toBe(pending)
  })

  it('提交回复后迟到的列表不能把已重新转为待审的旧回复恢复成公开', async () => {
    const { root, write } = await visit()
    const refresh = deferred()
    createForumReply.mockResolvedValueOnce({ success: true, data: publishedReply })
    listForumReplies.mockReturnValueOnce(refresh.promise)
    await write()
    click(root, '.reply-submit')
    await flush()
    click(root, '#reply-A .reply-self-actions button')
    await nextTick()
    updateForumReply.mockResolvedValueOnce({ success: true, data: { ...pendingReply, id: 'A' } })
    click(root, '.reply-edit-actions button')
    await flush()
    refresh.resolve({ success: true, data: [...replies('A').data, publishedReply] })
    await flush()
    expect(comments(root)).toBe('评 1')
    expect(root.querySelector('#reply-A')?.textContent).toContain('待审')
    expect(root.querySelector('#reply-R')).not.toBeNull()
  })

  it('提交待审回复成功但刷新失败仍能看到原列表和新回复', async () => {
    const { root, write, check } = await visit()
    createForumReply.mockResolvedValueOnce({ success: true, data: pendingReply })
    listForumReplies.mockRejectedValueOnce(new Error('列表不可用'))
    await write()
    click(root, '.reply-submit')
    await flush()
    check('A')
    expect(root.querySelector('#reply-R')?.textContent).toContain('待审')
    expect(comments(root)).toBe('评 1')
  })

  it.each([
    [false, pendingReply, '评 1'],
    [true, { ...publishedReply, state: 'pending_review' }, '评 1'],
    [false, publishedReply, '评 0'],
    [true, publishedReply, '评 0'],
  ] as const)('作者或版主成功删除时只扣公开回复 %#', async (moderator, reply, expected) => {
    ElMessageBox.confirm.mockResolvedValueOnce('confirm')
    deleteForumReply.mockResolvedValueOnce({ success: true })
    listForumReplies.mockResolvedValueOnce({ success: true, data: [reply] })
    const { root } = await visit(moderator)
    if (expected === '评 1') expect.soft(root.querySelector('#reply-R')?.textContent).toContain('待审')
    click(root, moderator ? '.reply-mod button' : '.reply-self-actions button:last-child')
    await flush()
    expect(deleteForumReply).toHaveBeenCalledWith('A', 'R')
    expect(root.querySelector('#reply-R')).toBeNull()
    expect(comments(root)).toBe(expected)
  })

  it.each([
    [publishedReply, pendingReply, '评 0'],
    [pendingReply, pendingReply, '评 1'],
    [publishedReply, publishedReply, '评 1'],
    [pendingReply, publishedReply, '评 2'],
  ] as const)('编辑按前后公开状态之差更新评论数和标记 %#', async (before, after, expected) => {
    listForumReplies.mockResolvedValueOnce({ success: true, data: [before] })
    updateForumReply.mockResolvedValueOnce({ success: true, data: after })
    const { root } = await visit()
    click(root, '.reply-self-actions button')
    await nextTick()
    click(root, '.reply-edit-actions button')
    await flush()
    expect(comments(root)).toBe(expected)
    expect(root.querySelector('#reply-R')?.textContent?.includes('待审')).toBe(after === pendingReply)
  })

  it.each([true, false])('本地回复仅在纯本地帖子计数 %#', async localPost => {
    const { root, write, go } = await visit()
    if (localPost) {
      saveLocalPost('author', {
        id: 'local:p', authorId: 'author', title: '本地主帖', body: '正文', excerpt: '正文',
        createdAtUtc: '2026-01-01T00:00:00Z', board: '默认', boardId: 'general', tags: [], state: 'local',
      })
      await go('local:p')
    } else {
      createForumReply.mockResolvedValueOnce({ success: true, data: { id: 'local:r', localOnly: true } })
    }
    await write()
    click(root, '.reply-submit')
    await flush()
    expect(comments(root)).toBe('评 1')
    ElMessageBox.confirm.mockResolvedValueOnce('confirm')
    click(root, '[id^="reply-local:"] .reply-self-actions button:last-child')
    await flush()
    expect(root.querySelector('[id^="reply-local:"]')).toBeNull()
    expect(comments(root)).toBe(localPost ? '评 0' : '评 1')
    expect(deleteForumReply).not.toHaveBeenCalled()
  })
})

describe('详情页举报', () => {
  const submit = '[role=dialog] button:last-child'
  const reason = '[role=dialog] input'

  it('已删除的帖子及其回复不显示举报入口', async () => {
    getForumPost.mockResolvedValueOnce({ success: true, data: { ...post('A').data, state: 'deleted' } })
    const { root } = await visit()
    expect(root.querySelector('.reply-row')).not.toBeNull()
    expect(root.querySelector('.report-bar, .reply-report')).toBeNull()
  })

  it('已删除的回复不可举报，可见的待审内容仍可举报', async () => {
    getForumPost.mockResolvedValueOnce({ success: true, data: { ...post('A').data, state: 'pending_review' } })
    listForumReplies.mockResolvedValueOnce({ success: true, data: [
      { ...replies('D').data[0], state: 'deleted' }, { ...pendingReply, state: 'pending_review' },
    ] })
    submitForumReport.mockResolvedValue({ success: true })
    const { root } = await visit()
    expect(root.querySelector('#reply-D .reply-report')).toBeNull()
    expect(root.querySelector('.report-bar')).not.toBeNull()
    click(root, '#reply-R .reply-report button')
    await nextTick()
    click(root, submit)
    await flush()
    expect(submitForumReport).toHaveBeenCalledWith(expect.objectContaining({ targetType: 'reply', targetId: 'R' }))
  })

  it('同一目标重复点击或取消后重开只发送一次，迟到成功不关闭新对话框', async () => {
    const pending = deferred()
    submitForumReport.mockReturnValue(pending.promise)
    const { root } = await visit()
    click(root, '.report-bar button')
    await nextTick()
    click(root, submit)
    click(root, submit)
    click(root, '[role=dialog] button')
    await nextTick()
    click(root, '.report-bar button')
    await nextTick()
    await typeInto(root, reason, '新说明')
    click(root, submit)
    pending.resolve({ success: true })
    await flush()
    expect(submitForumReport).toHaveBeenCalledOnce()
    expect(root.querySelector<HTMLInputElement>(reason)?.value).toBe('新说明')
    expect(ElMessage.success).not.toHaveBeenCalled()
  })

  it('帖子举报完成不影响同编号回复的举报、输入和提交状态', async () => {
    const old = deferred()
    const current = deferred()
    submitForumReport.mockReturnValueOnce(old.promise).mockReturnValue(current.promise)
    const { root, auth } = await visit()
    click(root, '.report-bar button')
    await nextTick()
    click(root, submit)
    click(root, '[role=dialog] button')
    await nextTick()
    click(root, '.reply-report button')
    await nextTick()
    await typeInto(root, reason, '回复说明')
    click(root, submit)
    expect(submitForumReport).toHaveBeenLastCalledWith({ targetType: 'reply', targetId: 'A', reason: '回复说明' })
    old.resolve({ success: true })
    await flush()
    expect(root.querySelector<HTMLInputElement>(reason)?.value).toBe('回复说明')
    expect(ElMessage.success).not.toHaveBeenCalled()
    click(root, submit)
    expect(submitForumReport).toHaveBeenCalledTimes(2)
    auth.applyAuthSession(token('author'), true)
    current.resolve({ success: true })
    await flush()
    expect(ElMessage.success).toHaveBeenCalledOnce()
    expect(root.querySelector('[role=dialog]')).toBeNull()
  })

  it.each(['客户端错误', '请求异常'])('%s时中文提示并保留输入，可重试', async mode => {
    if (mode === '客户端错误')
      submitForumReport.mockResolvedValueOnce({ success: false, code: 'REQUEST_FAILED', message: 'Network Error' })
    else submitForumReport.mockRejectedValueOnce(new Error('Network Error'))
    submitForumReport.mockResolvedValueOnce({ success: true })
    const { root } = await visit()
    click(root, '.report-bar button')
    await nextTick()
    await typeInto(root, reason, '补充说明')
    click(root, submit)
    await flush()
    expect(ElMessage.error).toHaveBeenCalledWith(expect.stringMatching(/网络.*重试/))
    expect(root.querySelector<HTMLInputElement>(reason)?.value).toBe('补充说明')
    click(root, submit)
    await flush()
    expect(submitForumReport).toHaveBeenCalledTimes(2)
    expect(root.querySelector('[role=dialog]')).toBeNull()
  })

  it('跨标签会话失效时旧请求不再提示，新操作不再发送', async () => {
    const pending = deferred()
    submitForumReport.mockReturnValue(pending.promise)
    const { root } = await visit()
    click(root, '.report-bar button')
    await nextTick()
    click(root, submit)
    localStorage.setItem('jissweb.session.generation', 'another-tab')
    pending.resolve({ success: false, message: '旧会话错误' })
    await flush()
    expect(ElMessage.error).not.toHaveBeenCalled()
    click(root, submit)
    expect(submitForumReport).toHaveBeenCalledOnce()
  })

  it('本地回复的举报不发送到服务端', async () => {
    listForumReplies.mockResolvedValueOnce(replies('local:r'))
    const { root } = await visit()
    click(root, '.reply-report button')
    await nextTick()
    click(root, submit)
    await flush()
    expect(submitForumReport).not.toHaveBeenCalled()
    expect(ElMessage.success).toHaveBeenCalledOnce()
    expect(root.querySelector('[role=dialog]')).toBeNull()
  })
})
