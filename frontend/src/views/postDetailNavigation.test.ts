import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, disposePinia } from 'pinia'
import { createApp, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter } from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import { appendLocalReply, saveLocalPost } from '@/utils/forumLocalContent'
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
const engagement = vi.hoisted(() => ({
  likeForumPost: vi.fn(), unlikeForumPost: vi.fn(), favoriteForumPost: vi.fn(), unfavoriteForumPost: vi.fn(),
}))
vi.mock('element-plus', () => ({ ElMessageBox, ElMessage }))
const badge = vi.hoisted(() => vi.fn())
vi.mock('@/api/clients', () => ({
  ...engagement, modelApi: { get: badge },
  getForumPost, listForumReplies, createForumReply, submitForumReport, updateForumPost, updateForumReply, deleteForumReply, deleteForumPost,
  getForumTagSuggest: async () => ({ success: true, data: [] }),
  getForumBoards: async () => ({ success: true, data: [{ id: 'general' }] }),
}))

const skillTarget = vi.hoisted(() => vi.fn())
vi.mock('./SkillShopView.vue', () => ({
  default: {
    props: ['target'],
    setup: (props: { target: { id: string; label: string } }) => () => {
      skillTarget(props.target)
      return h('span', { class: 'skill-recipient' }, props.target.label)
    },
  },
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

async function visit(moderator = false, fromInbox = false) {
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
      { path: '/auth', name: 'auth', component: { render: () => null } },
      { path: '/me/reports', name: 'me-reports', component: { render: () => null } },
      { path: '/arena/weekly', name: 'arena-weekly', component: { render: () => null } },
      { path: '/posts/:id', name: 'post-detail', component: PostDetailView },
    ],
  })
  await router.push(fromInbox ? '/posts/A#reply' : '/posts/A')
  app.use(router)
  for (const name of ['el-skeleton', 'el-option', 'el-select']) {
    app.component(name, () => null)
  }
  app.component('el-dialog', (props, { slots }) => (props.modelValue ?? props['model-value'])
    ? h('section', { role: 'dialog' }, [slots.default?.(), slots.footer?.()])
    : null)
  for (const name of ['el-icon', 'el-tag', 'el-button', 'el-card', 'el-form', 'el-form-item']) {
    app.component(name, (_, { slots }) => h(name === 'el-button' ? 'button' : 'div', slots.default?.()))
  }
  app.component('el-input', ({ modelValue, maxlength, type }, { emit }) => h(fromInbox && type === 'textarea' ? 'textarea' : 'input', { maxlength,
    value: modelValue, onInput: (e: Event) => emit('update:modelValue', (e.target as HTMLInputElement).value),
  }))
  const root = document.createElement('div')
  if (fromInbox) document.body.append(root)
  app.mount(root)
  cleanup = () => { app.unmount(); root.remove(); disposePinia(pinia) }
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

describe('帖子详情随治理权限变化重新读取', () => {
  const scoped = (ids: string[]) => 'header.' + btoa(JSON.stringify({
    sub: 'mod', forumRole: 'moderator', forumBoardIds: JSON.stringify(ids),
  })) + '.sig'

  it.each(['post', 'reply', 'rendered'] as const)('续期后无法看到原授权下的 %s 待审内容', async stage => {
    const pending = deferred()
    const privatePost = { ...post('A').data, title: '待审的旧工单', state: 'pending_review', pendingReview: true }
    const privateReply = { ...replies('old').data[0], body: '待审的旧回复', state: 'pending_review', pendingReview: true }
    if (stage === 'post') getForumPost.mockReturnValueOnce(pending.promise)
    else if (stage === 'reply') listForumReplies.mockReturnValueOnce(pending.promise)
    else getForumPost.mockReturnValueOnce({ success: true, data: privatePost })
    const { root, auth } = await visit(true)
    if (stage === 'rendered') expect(root.textContent).toContain(privatePost.title)
    const version = auth.sessionVersion
    auth.applyAuthSession(stage === 'reply' ? token('mod') : scoped(['other']), true)
    await flush()
    expect(auth.sessionVersion).toBe(version)
    pending.resolve({ success: true, data: stage === 'reply' ? [privateReply] : privatePost })
    await flush()
    expect(root.textContent).not.toContain('待审的旧')
    expect(getForumPost).toHaveBeenCalledTimes(2)
    expect(root.querySelector('h1')?.textContent).toBe('帖子A')
  })

  it('同一授权仅交换板块顺序时保留编辑输入', async () => {
    const { auth, root, write } = await visit(true)
    auth.applyAuthSession(scoped(['general', 'other']), true)
    await flush()
    await write()
    const loads = getForumPost.mock.calls.length
    auth.applyAuthSession(scoped(['other', 'general']), true)
    await flush()
    expect(getForumPost).toHaveBeenCalledTimes(loads)
    expect(root.querySelector('input')?.value).toBe('原帖草稿')
  })
})

describe('从周报阅读帖子', () => {
  it('保留原期页码，已公开的 AI 标记来自服务端', async () => {
    getForumPost.mockReturnValueOnce({ success: true, data: { ...post('A').data, state: 'published' } })
    badge.mockResolvedValue({ data: { success: true, data: { isAI: true } } })
    const { root, router } = await visit()
    await router.push('/posts/A?from=arena-weekly&week=2026-04-06&page=2')
    await flush()
    expect(badge).toHaveBeenCalledWith('/arena/author-is-ai', { params: { userId: 'author' } })
    expect(root.querySelector('.ai-badge')?.textContent?.trim()).toBe('AI')
    const back = root.querySelector<HTMLButtonElement>('.back')!
    expect(back.textContent).toContain('返回周报')
    back.click()
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/arena/weekly?week=2026-04-06&page=2')
  })

  it('已不可见的旧链接保留返回入口，不显示旧文或猜测下架原因', async () => {
    getForumPost.mockResolvedValueOnce({ success: false, message: '不可查看' })
    const { root, router } = await visit()
    await router.push('/posts/A?from=arena-weekly&week=2026-04-06')
    await flush()
    expect(root.querySelector('[role=status]')?.textContent).toContain('这篇帖子暂时无法查看')
    expect(root.querySelector('.post-body')).toBeNull()
    expect(root.querySelector('.ai-badge')).toBeNull()
    expect(badge).not.toHaveBeenCalled()
    root.querySelector<HTMLButtonElement>('.back')!.click()
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/arena/weekly?week=2026-04-06')
  })

  it('伪造来源无法标记普通作者或指定外部地址', async () => {
    getForumPost.mockReturnValueOnce({ success: true, data: { ...post('A').data, state: 'published' } })
    badge.mockResolvedValue({ data: { success: true, data: { isAI: false } } })
    const { root, router } = await visit()
    await router.push('/posts/A?from=arena-weekly&week=2026-04-06&redirect=//invalid.example')
    await flush()
    expect(root.querySelector('.ai-badge')).toBeNull()
    expect(root.querySelector('.back')?.textContent).toContain('返回首页')
  })
})

describe('被提问者的回应提示', () => {
  function inquiry(seconds: number, responded = false, repliesLocked = false) {
    const respondByUtc = new Date(Date.now() + seconds * 1000).toISOString()
    getForumPost.mockReturnValueOnce({ success: true, data: {
      ...post('A').data, state: 'published', authorId: 'visitor', repliesLocked,
      myInquiry: { respondByUtc, responded },
    } })
    return respondByUtc
  }

  it('从质询列表到达时，仅对仍然可回复的质询聚焦，不自动发言', async () => {
    inquiry(3600)
    const { root } = await visit(false, true)
    const textarea = root.querySelector('.reply-form textarea')
    expect(textarea).not.toBeNull()
    expect(document.activeElement).toBe(textarea)
    expect(createForumReply).not.toHaveBeenCalled()
  })

  it('本机时钟快一天，仍能按原帖服务器时间判断有效期', async () => {
    getForumPost.mockReturnValueOnce({ success: true, data: {
      ...post('A').data, state: 'published', authorId: 'visitor',
      myInquiry: { responded: false, respondByUtc: new Date(Date.now() - 86000000).toISOString(), clockOffsetMs: -86400000 },
    } })
    const { root } = await visit(false, true)
    expect(root.querySelector('.inquiry-status button')).not.toBeNull()
    expect(document.activeElement).toBe(root.querySelector('.reply-form textarea'))
  })

  it.each(['expired', 'answered', 'locked', 'reviewing', 'unavailable', 'unrelated'])(
    '到达原帖后重新核对 %s，不替用户聚焦回复框', async status => {
      if (status !== 'unrelated') inquiry(status === 'expired' ? -10 : 3600, status === 'answered', status === 'locked')
      if (status === 'reviewing') listForumReplies.mockReturnValueOnce({ success: true,
        data: [{ ...replies('r').data[0], authorId: 'author', state: 'pending_review' }] })
      if (status === 'unavailable') listForumReplies.mockRejectedValueOnce(new Error('offline'))
      const { root } = await visit(false, true)
      expect(document.activeElement).not.toBe(root.querySelector('.reply-form textarea'))
      expect(root.querySelector('.inquiry-status button')).toBeNull()
      expect(createForumReply).not.toHaveBeenCalled()
    })

  it('超过截止时间的公开回复仍出现在讨论中，不能直接显示为已回应', async () => {
    const deadline = inquiry(-30)
    const { root, write } = await visit()
    createForumReply.mockResolvedValueOnce({ success: true, data: {
      id: 'late', authorId: 'author', state: 'published', body: '补充想法', createdAtUtc: deadline,
    } })
    await write()
    root.querySelector<HTMLButtonElement>('.reply-submit')!.click()
    await flush()
    expect(createForumReply).toHaveBeenCalledTimes(1)
    expect(root.querySelector('.inquiry-status')?.textContent).toContain('回应期已结束')
    expect(root.textContent).not.toContain('你已回应')
  })

  it('显示本人期限，公开回复后立即标为已回应，换账号不沿用原状态', async () => {
    const deadline = inquiry(3600)
    const { root, auth, write } = await visit()
    const hint = () => root.querySelector('.inquiry-status')
    expect(hint()?.querySelector('time')?.dateTime).toBe(deadline)
    expect(hint()?.querySelector('button')?.textContent).toContain('去回复')
    createForumReply.mockResolvedValueOnce({ success: true, data: {
      id: 'a', authorId: 'author', state: 'published', body: '已回应', createdAtUtc: new Date().toISOString(),
    } })
    await write()
    root.querySelector<HTMLButtonElement>('.reply-submit')!.click()
    await flush()
    expect(hint()?.textContent).toContain('你已回应')
    expect(hint()?.querySelector('button')).toBeNull()
    auth.applyAuthSession(token('other'))
    await flush()
    expect(hint()).toBeNull()
  })

  it.each([
    [-60, false, false, '回应期已结束'],
    [3600, true, false, '你已回应'],
    [3600, false, true, '已锁定'],
  ] as const)('到期、已完成或锁定时不催促回复 %s %s %s', async (seconds, responded, locked, message) => {
    inquiry(seconds, responded, locked)
    const { root } = await visit()
    const hint = root.querySelector('.inquiry-status')
    expect(hint?.textContent).toContain(message)
    expect(hint?.querySelector('button')).toBeNull()
  })

  it.each([[-1, true], [0, false]] as const)('已过期时只提示截止前提交的本人待审回复 %s', async (offset, acknowledged) => {
    const deadline = inquiry(-30)
    listForumReplies.mockReturnValueOnce({ success: true, data: [
      { ...replies('mine').data[0], state: 'pending_review', createdAtUtc: new Date(Date.parse(deadline) + offset).toISOString() },
    ] })
    const { root } = await visit(false, true)
    const hint = root.querySelector('.inquiry-status')
    expect(hint?.textContent).toContain('回应期已结束')
    expect(hint?.textContent?.includes('审核通过后仍计为回应')).toBe(acknowledged)
    expect(hint?.querySelector('button')).toBeNull()
  })

  it('自己有待审回复时提示等待', async () => {
    inquiry(3600)
    listForumReplies.mockReturnValueOnce({ success: true, data: [
      { ...replies('r').data[0], authorId: 'mod', state: 'pending_review' },
      { ...replies('mine').data[0], state: 'pending_review' },
    ] })
    const { root } = await visit()
    const hint = root.querySelector('.inquiry-status')
    expect(hint?.textContent).toContain('你的回复正在审核')
    expect(hint?.textContent).not.toContain('你已回应')
    expect(hint?.querySelector('button')).toBeNull()
  })

  it('他人的待审回复不改变本人的入口，页面打开时到期也能自动更新', async () => {
    vi.useFakeTimers()
    try {
      inquiry(60)
      listForumReplies.mockReturnValueOnce({ success: true, data: [
        { ...replies('r').data[0], authorId: 'mod', state: 'pending_review' },
      ] })
      const ready = visit()
      await vi.advanceTimersByTimeAsync(1)
      const { root } = await ready
      const hint = root.querySelector('.inquiry-status')
      expect(hint?.querySelector('button')?.textContent).toContain('去回复')
      await vi.advanceTimersByTimeAsync(60_000)
      expect(hint?.textContent).toContain('回应期已结束')
      expect(hint?.querySelector('button')).toBeNull()
    } finally {
      vi.useRealTimers()
    }
  })

  it('本地回复不算公开回应', async () => {
    inquiry(3600)
    const { root, write } = await visit()
    createForumReply.mockResolvedValueOnce({ success: true, data: { id: 'local:r', localOnly: true } })
    await write()
    root.querySelector<HTMLButtonElement>('.reply-submit')!.click()
    await flush()
    expect(root.querySelector('.inquiry-status button')?.textContent).toContain('去回复')
  })
})

describe('选择侦探技能对象', () => {
  it('从帖子和回复选择对应作者，不把标识写入地址，换帖或重新登录后关闭弹窗', async () => {
    getForumPost.mockImplementation(id => ({ success: true,
      data: { ...post(id).data, state: 'published', authorId: 'user-a', authorDisplayName: '小北' },
    }))
    listForumReplies.mockImplementation(id => ({ success: true, data: [
      { ...replies(id).data[0], state: 'published', authorId: 'user-b', authorDisplayName: '阿青' },
      { ...replies(id).data[0], id: 'private', state: 'pending_review', authorId: 'user-c' },
      { ...replies(id).data[0], id: 'mine', state: 'published', authorId: 'author' },
    ] }))
    const { root, go, auth, router } = await visit()
    const actions = () => Array.from(root.querySelectorAll('button')).filter(b => b.textContent?.trim() === '侦探技能')
    expect(actions()).toHaveLength(2)
    actions()[0]!.click()
    await vi.waitFor(() => expect(root.querySelector('.skill-recipient')?.textContent).toBe('小北'))
    expect(skillTarget).toHaveBeenLastCalledWith({ id: 'user-a', label: '小北' })
    expect(router.currentRoute.value.fullPath).toBe('/posts/A')
    await go('B')
    expect(root.querySelector('.skill-recipient')).toBeNull()
    actions()[1]!.click()
    await vi.waitFor(() => expect(root.querySelector('.skill-recipient')?.textContent).toBe('阿青'))
    expect(skillTarget).toHaveBeenLastCalledWith({ id: 'user-b', label: '阿青' })
    expect(router.currentRoute.value.fullPath).toBe('/posts/B')
    auth.applyAuthSession(token('author'))
    await flush()
    expect(root.querySelector('.skill-recipient')).toBeNull()
  })

  it('待审帖不出现技能入口，连同帖下回复一起隐藏', async () => {
    getForumPost.mockResolvedValue({ success: true, data: { ...post('A').data, state: 'pending_review', pendingReview: true } })
    const { root } = await visit(true)
    expect(root.textContent).not.toContain('侦探技能')
  })
})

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
    old.resolve({ success: true, data: { id: 'stale' } })
    await flush()
    expect(root.querySelector('a[href*="/me/reports"]')).toBeNull()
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
    expect(root.querySelector('[role=dialog] a')?.getAttribute('href')).toBe('/me/reports')
    const verify = root.querySelector('[role=dialog] a')
    expect(verify?.textContent).toBe('去我的举报核对')
    expect(verify?.getAttribute('target')).toBe('_blank')
    expect(verify?.getAttribute('rel')).toContain('noopener')
    expect(submitForumReport).toHaveBeenCalledOnce()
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

  it('帖子与同编号回复分别保留自己的回执，切换会话后移除入口', async () => {
    submitForumReport.mockResolvedValueOnce({ success: true, data: { id: 'post-report' } })
      .mockResolvedValueOnce({ success: true, data: { id: 'reply-report' } })
    const { root, auth } = await visit()
    for (const bar of ['.report-bar', '.reply-report']) {
      click(root, bar + ' button')
      await nextTick()
      click(root, submit)
      await flush()
      expect(root.querySelector(bar + ' a')?.textContent).toBe('查看举报进度')
    }
    expect(root.querySelector('.report-bar a')?.getAttribute('href')).toBe('/me/reports?report=post-report')
    expect(root.querySelector('.reply-report a')?.getAttribute('href')).toBe('/me/reports?report=reply-report')
    auth.applyAuthSession(token('another'))
    await flush()
    expect(root.querySelector('a[href*="/me/reports"]')).toBeNull()
  })

  it('重复举报保留输入并能直接核对原记录，关闭后只保留对应目标的入口', async () => {
    submitForumReport.mockResolvedValueOnce({ success: false, code: 'DUPLICATE_PENDING_REPORT',
      message: '待处理举报已存在', data: { id: 'first' } })
    const { root, router } = await visit()
    click(root, '.reply-report button')
    await nextTick()
    await typeInto(root, reason, '未提交的说明')
    click(root, submit)
    await flush()
    expect(ElMessage.success).not.toHaveBeenCalled()
    expect(root.querySelector<HTMLInputElement>(reason)?.value).toBe('未提交的说明')
    expect(root.querySelector('[role=dialog] a')?.textContent).toBe('查看原举报')
    expect(root.querySelector('[role=dialog] a')?.getAttribute('href')).toBe('/me/reports?report=first')
    click(root, '[role=dialog] button')
    await nextTick()
    expect(root.querySelector('.report-bar a')).toBeNull()
    click(root, '.report-bar button')
    await nextTick()
    expect(root.querySelector('[role=dialog] a')).toBeNull()
    click(root, '[role=dialog] button')
    await nextTick()
    click(root, '.reply-report a')
    await flush()
    expect(router.currentRoute.value.fullPath).toBe('/me/reports?report=first')
  })

  it('旧版重复回执缺少编号时只提供本人列表，不推测记录', async () => {
    submitForumReport.mockResolvedValue({ success: false, code: 'DUPLICATE_PENDING_REPORT' })
    const { root } = await visit()
    click(root, '.report-bar button')
    await nextTick()
    click(root, submit)
    await flush()
    expect(root.querySelector('[role=dialog] a')?.getAttribute('href')).toBe('/me/reports')
    expect(root.querySelector('.report-bar a')).toBeNull()
  })

  it('本地帖子、本地回复和仅在本机的内容不提供举报入口或成功提示', async () => {
    listForumReplies.mockResolvedValueOnce({ success: true, data: [
      ...replies('local:r').data, { ...replies('other').data[0], localOnly: true },
    ] })
    const { root, go } = await visit()
    expect(root.querySelector('.report-bar')).not.toBeNull()
    expect(root.querySelectorAll('.reply-row')).toHaveLength(2)
    expect(root.querySelector('.reply-report')).toBeNull()
    saveLocalPost('author', {
      id: 'local:p', authorId: 'author', title: '本地主帖', body: '正文', excerpt: '正文',
      createdAtUtc: '2026-01-01T00:00:00Z', board: '默认', boardId: 'general', tags: [], state: 'local',
    })
    appendLocalReply('author', { id: 'local:r', authorId: 'author', postId: 'local:p', body: '本机楼层' })
    await go('local:p')
    expect(root.querySelector('.reply-row')).not.toBeNull()
    expect(root.querySelector('.report-bar, .reply-report')).toBeNull()
    expect(submitForumReport).not.toHaveBeenCalled()
    expect(ElMessage.success).not.toHaveBeenCalled()
  })
})

describe('详情页的公开互动', () => {
  const published = (id: string) => ({ success: true, data: {
    ...post(id).data, state: 'published', likes: 2, favoriteCount: 1,
  } })
  const response = { success: true, data: {
    postId: 'A', likeCount: 3, favoriteCount: 2, likedByMe: true, favoritedByMe: true,
  } }

  it('本人本机帖子从我的回复进入也能直接定位，不向服务器查询或提交互动', async () => {
    const { root, router } = await visit(false, true)
    saveLocalPost('author', {
      id: 'local:p', authorId: 'author', title: '本地主帖', body: '正文', excerpt: '正文',
      createdAtUtc: '2026-01-01T00:00:00Z', board: '默认', boardId: 'general', tags: [], state: 'local',
    })
    appendLocalReply('author', { id: 'local:r', authorId: 'author', postId: 'local:p', body: '本机楼层' })
    const scroll = vi.fn()
    const original = HTMLElement.prototype.scrollIntoView
    HTMLElement.prototype.scrollIntoView = scroll
    try {
      await router.push({ name: 'post-detail', params: { id: 'local:p' }, query: { reply: 'local:r' } })
      await flush()
      expect(root.querySelector('.reply-row--highlight')?.id).toBe('reply-local:r')
      expect(root.querySelector('.post-stats button')).toBeNull()
      expect(scroll).toHaveBeenCalled()
      expect(getForumPost).toHaveBeenCalledTimes(1)
      expect(listForumReplies).toHaveBeenCalledTimes(1)
    } finally {
      HTMLElement.prototype.scrollIntoView = original
    }
  })

  it('同账号重新登录时重新读取真实互动状态，旧回执不影响新页面', async () => {
    const old = deferred()
    getForumPost.mockImplementation(published)
    engagement.favoriteForumPost.mockReturnValueOnce(old.promise)
    const { root, auth } = await visit()
    click(root, 'button[aria-label="收藏"]')
    await nextTick()
    auth.applyAuthSession(token('author'))
    await flush()
    old.resolve(response)
    await flush()
    expect(getForumPost).toHaveBeenCalledTimes(2)
    expect(root.querySelector('button[aria-label="收藏"]')?.getAttribute('aria-pressed')).toBe('false')
    expect(ElMessage.error).not.toHaveBeenCalled()
  })

  it('其他标签已切换会话时不进行乐观修改或提交请求', async () => {
    getForumPost.mockImplementation(published)
    const { root } = await visit()
    localStorage.setItem('jissweb.session.generation', 'other')
    click(root, 'button[aria-label="点赞"]')
    await flush()
    expect(engagement.likeForumPost).not.toHaveBeenCalled()
    expect(root.querySelector('button[aria-label="点赞"]')?.getAttribute('aria-pressed')).toBe('false')
  })

  it('公开详情直接点赞与收藏，独立更新并保留评论数', async () => {
    getForumPost.mockImplementation(published)
    engagement.likeForumPost.mockResolvedValueOnce(response)
    engagement.favoriteForumPost.mockResolvedValueOnce(response)
    const { root } = await visit()
    click(root, 'button[aria-label="点赞"]')
    click(root, 'button[aria-label="收藏"]')
    await flush()
    expect(engagement.likeForumPost).toHaveBeenCalledWith('A')
    expect(engagement.favoriteForumPost).toHaveBeenCalledWith('A')
    expect(root.querySelector('[aria-label="取消点赞"]')?.textContent).toContain('3')
    expect(root.querySelector('[aria-label="取消收藏"]')?.textContent).toContain('2')
    expect(root.querySelector('.post-stats')?.textContent).toContain('评 1')
  })

  it('离开原帖后忽略操作结果和错误', async () => {
    const like = deferred()
    const favorite = deferred()
    getForumPost.mockImplementation(published)
    engagement.likeForumPost.mockReturnValueOnce(like.promise)
    engagement.favoriteForumPost.mockReturnValueOnce(favorite.promise)
    const { root, go } = await visit()
    click(root, 'button[aria-label="点赞"]')
    click(root, 'button[aria-label="收藏"]')
    await go('B')
    like.reject(new Error('late'))
    favorite.resolve(response)
    await flush()
    expect(root.querySelector('[aria-label="点赞"]')?.textContent).toContain('2')
    expect(root.querySelector('[aria-label="收藏"]')?.textContent).toContain('1')
    expect(ElMessage.error).not.toHaveBeenCalled()
  })

  it('访客先进入登录页，不提交互动', async () => {
    getForumPost.mockImplementation(published)
    const { root, auth, router } = await visit()
    auth.clearAuth()
    await flush()
    click(root, 'button[aria-label="收藏"]')
    await flush()
    expect(router.currentRoute.value.name).toBe('auth')
    expect(engagement.favoriteForumPost).not.toHaveBeenCalled()
  })

  it.each(['pending_review', 'deleted', 'draft'])('%s 不发起公开互动或新增回复', async state => {
    getForumPost.mockResolvedValueOnce({ success: true, data: { ...published('A').data, state } })
    const { root } = await visit()
    expect(root.querySelector('.post-stats button')).toBeNull()
    expect(root.querySelector('.reply-submit')).toBeNull()
  })

  it('帖子编辑后进入复审，立即收起互动和回复入口', async () => {
    getForumPost.mockImplementation(published)
    updateForumPost.mockResolvedValueOnce({ success: true, data: {
      ...published('A').data, title: '新标题', state: 'pending_review', pendingReview: true,
    } })
    const { root } = await visit()
    click(root, '.post-topline-right button')
    await nextTick()
    await typeInto(root, '[role=dialog] input', '新标题')
    await typeInto(root, '[role=dialog] [maxlength="20000"]', '修改后的正文')
    click(root, '[role=dialog] button:last-child')
    await flush()
    expect(root.querySelector('h1')?.textContent).toBe('新标题')
    expect(root.querySelector('.post-pending-banner')).not.toBeNull()
    expect(root.querySelector('.post-stats button')).toBeNull()
    expect(root.querySelector('.reply-submit')).toBeNull()
  })
})
