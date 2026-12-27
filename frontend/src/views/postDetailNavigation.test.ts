import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, disposePinia } from 'pinia'
import { createApp, h, nextTick } from 'vue'
import { createMemoryHistory, createRouter } from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import App from '@/App.vue'
import PostDetailView from './PostDetailView.vue'

vi.mock('@/components/layout/AppHeader.vue', () => ({ default: () => null }))
vi.mock('@/components/layout/AppFooter.vue', () => ({ default: () => null }))
vi.mock('@/components/legal/LegalDialogs.vue', () => ({ default: () => null }))
vi.mock('@/components/forum/ForumPostGovernancePanel.vue', () => ({
  default: {
    props: ['postId'],
    setup: (props: { postId: string }) => () => h('span', { class: 'target' }, props.postId),
  },
}))
const { ElMessage, ElMessageBox, getForumPost, listForumReplies, createForumReply, deleteForumPost } = vi.hoisted(() => ({
  ElMessageBox: { confirm: vi.fn() },
  ElMessage: { error: vi.fn(), warning: vi.fn(), success: vi.fn(), info: vi.fn() },
  getForumPost: vi.fn(), listForumReplies: vi.fn(), createForumReply: vi.fn(), deleteForumPost: vi.fn(),
}))
vi.mock('element-plus', () => ({ ElMessageBox, ElMessage }))
vi.mock('@/api/clients', () => ({
  getForumPost, listForumReplies, createForumReply, deleteForumPost,
  getForumBoards: async () => ({ success: true, data: [{ id: 'general' }] }),
}))

const post = (id: string) => ({
  success: true,
  data: { id, title: '帖子' + id, authorId: 'author', board: 'general', body: id, tags: [], comments: 1 },
})
const replies = (id: string) => ({
  success: true, data: [{ id, authorId: 'author', body: '回复' + id }],
})
const token = (sub: string) => 'header.' + btoa(JSON.stringify({ sub })) + '.sig'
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

async function visit() {
  sessionStorage.clear()
  localStorage.clear()
  const app = createApp(App)
  const pinia = createPinia()
  app.use(pinia)
  const auth = useAuthStore()
  auth.applyAuthSession(token('author'))
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: { render: () => null } },
      { path: '/posts/:id', name: 'post-detail', component: PostDetailView },
    ],
  })
  await router.push('/posts/A')
  app.use(router)
  for (const name of ['el-skeleton', 'el-dialog', 'el-option', 'el-select', 'el-form', 'el-form-item']) {
    app.component(name, () => null)
  }
  for (const name of ['el-tag', 'el-button', 'el-card']) {
    app.component(name, (_, { slots }) => h(name === 'el-button' ? 'button' : 'div', slots.default?.()))
  }
  app.component('el-input', ({ modelValue }, { emit }) => h('input', {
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
