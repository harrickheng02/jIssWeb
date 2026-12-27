import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { createApp, nextTick } from 'vue'
import { createPinia, disposePinia } from 'pinia'
import ElementPlus, { ElMessage, ElMessageBox } from 'element-plus'
import { useAuthStore } from '@/stores/auth'
import MeDraftsView from './MeDraftsView.vue'

const { api, push } = vi.hoisted(() => ({
  api: {
    getMyDrafts: vi.fn(), deleteDraft: vi.fn(), publishDraft: vi.fn(), getForumPost: vi.fn(),
    getForumBoards: vi.fn(), getForumTagSuggest: vi.fn(), updateDraft: vi.fn(),
  },
  push: vi.fn(),
}))
vi.mock('@/api/clients', () => api)
vi.mock('vue-router', () => ({ useRouter: () => ({ push }), useRoute: () => ({ path: '/me/drafts' }) }))

const ok = (data: unknown) => ({ success: true, data })
const token = (sub: string) => 'x.' + btoa(JSON.stringify({ sub })) + '.sig'
const first = { id: 'a', title: '第一篇' }
const second = { id: 'b', title: '第二篇' }
const page = (...items: typeof first[]) => ok({ items, totalCount: items.length })
function delay(mock: ReturnType<typeof vi.fn>) {
  let finish!: (result: unknown) => void
  mock.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  return finish
}

let root: HTMLElement
let auth: ReturnType<typeof useAuthStore>
let teardown: () => void
const title = (row: number) => root.querySelectorAll<HTMLElement>('.draft-title')[row]
const button = (row: number, name: string) =>
  [...root.querySelectorAll('.draft-actions')[row].querySelectorAll('button')]
    .find(b => b.textContent?.trim() === name)!
const editor = () => root.querySelector<HTMLInputElement>('input[maxlength="200"]')

beforeEach(async () => {
  sessionStorage.clear()
  localStorage.clear()
  vi.spyOn(ElMessageBox, 'confirm').mockResolvedValue('confirm' as Awaited<ReturnType<typeof ElMessageBox.confirm>>)
  vi.spyOn(ElMessage, 'success').mockReturnValue({ close: vi.fn() })
  vi.spyOn(ElMessage, 'error').mockReturnValue({ close: vi.fn() })
  api.getMyDrafts.mockResolvedValue(page(first, second))
  api.getForumBoards.mockResolvedValue(ok([{ id: 'general', title: '默认' }]))
  api.getForumTagSuggest.mockResolvedValue(ok([]))
  await mountDraftPage()
})

async function mountDraftPage() {
  const pinia = createPinia()
  auth = useAuthStore(pinia)
  auth.applyAuthSession(token('one'))
  root = document.createElement('div')
  document.body.appendChild(root)
  const app = createApp(MeDraftsView).use(pinia).use(ElementPlus)
  app.mount(root)
  teardown = () => {
    teardown = () => {}
    app.unmount()
    disposePinia(pinia)
    root.remove()
  }
  await nextTick()
  await nextTick()
}

afterEach(() => {
  teardown()
  vi.restoreAllMocks()
  vi.resetAllMocks()
})

it.each(['发布', '删除'])('%s期间保留同一草稿写入互斥，续期不解除，其他行可用', async action => {
  const finish = delay(action === '发布' ? api.publishDraft : api.deleteDraft)
  button(0, action).click()
  await nextTick()
  auth.applyAuthSession(token('one') + 'renew', true)
  await nextTick()
  button(0, '发布').click()
  button(0, '删除').click()
  await nextTick()
  expect(ElMessageBox.confirm).toHaveBeenCalledTimes(1)
  expect(api.publishDraft).toHaveBeenCalledTimes(action === '发布' ? 1 : 0)
  expect(api.deleteDraft).toHaveBeenCalledTimes(action === '删除' ? 1 : 0)
  api.getForumPost.mockResolvedValueOnce(ok(second))
  title(1).click()
  await nextTick()
  expect(api.getForumPost).toHaveBeenCalledExactlyOnceWith(second.id)
  finish({ success: false, message: '写入失败' })
  await vi.waitFor(() => expect(button(0, action).disabled).toBe(false))
})

it('删除完成后，迟到的详情不能重新打开编辑器', async () => {
  const finish = delay(api.getForumPost)
  api.deleteDraft.mockResolvedValueOnce(ok({}))
  api.getMyDrafts.mockResolvedValueOnce(page(second))
  title(0).click()
  button(0, '删除').click()
  await vi.waitFor(() => expect(title(0)?.textContent).toBe(second.title))
  finish(ok(first))
  await nextTick()
  await nextTick()
  await nextTick()
  expect(editor()).toBeNull()
})

it.each([true, false])('编辑第二篇后忽略第一篇的迟到响应，成功=%s', async success => {
  const finish = delay(api.getForumPost)
  api.getForumPost.mockResolvedValueOnce(ok(second))
  title(0).click()
  title(1).click()
  await vi.waitFor(() => expect(editor()?.value).toBe(second.title))
  finish(success ? ok(first) : { success: false, message: '旧错误' })
  await nextTick()
  await nextTick()
  await nextTick()
  expect(editor()?.value).toBe(second.title)
  expect(ElMessage.error).not.toHaveBeenCalled()
})

it('切换账号立即释放操作状态，旧回包不干扰新操作', async () => {
  const previous = delay(api.deleteDraft)
  button(0, '删除').click()
  await nextTick()
  auth.applyAuthSession(token('two'))
  await nextTick()
  await vi.waitFor(() => expect(title(0)?.textContent).toBe(first.title))
  const current = delay(api.publishDraft)
  button(0, '发布').click()
  await nextTick()
  expect(api.publishDraft).toHaveBeenCalledOnce()
  previous(ok({}))
  await nextTick()
  await nextTick()
  expect(button(0, '删除').disabled).toBe(true)
  expect(ElMessage.success).not.toHaveBeenCalled()
  current(ok({}))
  await vi.waitFor(() => expect(push).toHaveBeenCalledOnce())
})

it('不同草稿相继删除，第一次刷新迟到时不能还原第二篇', async () => {
  const stale = delay(api.getMyDrafts)
  const recent = delay(api.getMyDrafts)
  const a = delay(api.deleteDraft)
  const b = delay(api.deleteDraft)
  button(0, '删除').click()
  await nextTick()
  button(1, '删除').click()
  await nextTick()
  expect(api.deleteDraft).toHaveBeenCalledTimes(2)
  a(ok({}))
  await vi.waitFor(() => expect(api.getMyDrafts).toHaveBeenCalledTimes(2))
  b(ok({}))
  await vi.waitFor(() => expect(api.getMyDrafts).toHaveBeenCalledTimes(3))
  recent(page())
  await vi.waitFor(() => expect(root.textContent).toContain('暂无草稿'))
  stale(page(second))
  await nextTick()
  await nextTick()
  expect(title(0)).toBeUndefined()
})

it('发布完成时不打断已打开的另一篇草稿', async () => {
  const finish = delay(api.publishDraft)
  button(0, '发布').click()
  await nextTick()
  api.getForumPost.mockResolvedValueOnce(ok(second))
  title(1).click()
  await vi.waitFor(() => expect(editor()?.value).toBe(second.title))
  finish(ok({}))
  await vi.waitFor(() => expect(ElMessage.success).toHaveBeenCalledOnce())
  expect(push).not.toHaveBeenCalled()
})

const actionButton = (selector: string, name: string) =>
  [...root.querySelectorAll<HTMLButtonElement>(selector)].find(b => b.textContent?.trim() === name)!

async function startWrite(action: string) {
  api.getForumPost.mockResolvedValueOnce(ok({ ...first, body: '正文', board: '默认' }))
  const finish = delay(api.updateDraft)
  title(0).click()
  await vi.waitFor(() => expect(editor()?.value).toBe(first.title))
  actionButton('.el-dialog__footer button', action).click()
  await nextTick()
  expect(api.updateDraft).toHaveBeenCalledOnce()
  return finish
}

it.each(['保存草稿', '发布'])('编辑器%s期间不能关闭或继续操作同一篇草稿，失败后可以重试', async action => {
  const finish = await startWrite(action)
  const cancel = () => actionButton('.el-dialog__footer button', '取消')
  expect(cancel().disabled).toBe(true)
  expect(root.querySelector('.el-dialog__headerbtn')).toBeNull()
  expect(editor()?.disabled).toBe(true)
  for (const name of ['保存草稿', '发布']) {
    expect(actionButton('.el-dialog__footer button', name).disabled).toBe(true)
    actionButton('.el-dialog__footer button', name).click()
  }
  button(0, '删除').click()
  title(0).click()
  await nextTick()
  expect(ElMessageBox.confirm).not.toHaveBeenCalled()
  expect(api.getForumPost).toHaveBeenCalledOnce()
  expect(api.updateDraft).toHaveBeenCalledOnce()
  finish({ success: false, message: '稍后重试' })
  await vi.waitFor(() => expect(cancel().disabled).toBe(false))
  expect(editor()?.disabled).toBe(false)
  expect(editor()?.value).toBe(first.title)
  expect(api.publishDraft).not.toHaveBeenCalled()
})

it('离开页面后旧删除确认不再执行', async () => {
  let accept!: () => void
  vi.mocked(ElMessageBox.confirm).mockImplementationOnce(() =>
    new Promise(resolve => { accept = () => resolve('confirm' as Awaited<ReturnType<typeof ElMessageBox.confirm>>) }))
  button(0, '删除').click()
  teardown()
  accept()
  await nextTick()
  expect(api.deleteDraft).not.toHaveBeenCalled()
})

it('离开编辑器页面后迟到的保存不能继续发布', async () => {
  const finish = await startWrite('发布')
  teardown()
  finish(ok({}))
  await nextTick()
  await nextTick()
  expect(api.publishDraft).not.toHaveBeenCalled()
  expect(push).not.toHaveBeenCalled()
})

it('删除末页唯一一篇后只补查一次有效页', async () => {
  api.getMyDrafts.mockResolvedValueOnce(ok({ items: [first], totalCount: 11 }))
  auth.applyAuthSession(token('two'))
  await vi.waitFor(() => expect(root.textContent).toContain('第 1 / 2 页'))
  api.getMyDrafts.mockResolvedValueOnce(ok({ items: [second], totalCount: 11 }))
  actionButton('.pager button', '下一页').click()
  await vi.waitFor(() => expect(title(0)?.textContent).toBe(second.title))
  api.deleteDraft.mockResolvedValueOnce(ok({}))
  api.getMyDrafts.mockResolvedValueOnce(ok({ items: [], totalCount: 10 }))
    .mockResolvedValueOnce(ok({ items: [first], totalCount: 10 }))
  button(0, '删除').click()
  await vi.waitFor(() => expect(root.textContent).toContain('第 1 / 1 页'))
  expect(title(0).textContent).toBe(first.title)
  expect(api.getMyDrafts.mock.calls.map(call => call[0])).toEqual([1, 1, 2, 2, 1])
})

it('原板块不可用时不能默认改到第一块，保留正文等待作者选择', async () => {
  api.getForumPost.mockResolvedValueOnce(ok({ ...first, body: '未发布', board: '已停用' }))
  title(0).click()
  await vi.waitFor(() => expect(editor()?.value).toBe(first.title))
  expect(actionButton('.el-dialog__footer button', '保存草稿').disabled).toBe(true)
  expect(actionButton('.el-dialog__footer button', '发布').disabled).toBe(true)
  expect(root.textContent).toContain('请选择可用板块')
  expect(root.querySelector('textarea')?.value).toBe('未发布')
})

it('加载板块失败后重试时使用原草稿的板块，保留正在编辑的内容', async () => {
  teardown()
  vi.spyOn(ElMessage, 'warning').mockReturnValue({ close: vi.fn() })
  api.getForumBoards.mockResolvedValueOnce(ok([]))
    .mockResolvedValueOnce(ok([{ id: 'general', title: '默认' }, { id: 'tech', title: '技术' }]))
  await mountDraftPage()
  api.getForumPost.mockResolvedValueOnce(ok({ ...first, body: '未发布', board: '技术' }))
  title(0).click()
  await vi.waitFor(() => expect(editor()?.value).toBe(first.title))
  const save = () => actionButton('.el-dialog__footer button', '保存草稿')
  expect(save().disabled).toBe(true)
  editor()!.value = '新标题'
  editor()!.dispatchEvent(new Event('input', { bubbles: true }))
  actionButton('.el-dialog button', '重试加载板块').click()
  await vi.waitFor(() => expect(save().disabled).toBe(false))
  api.updateDraft.mockResolvedValueOnce(ok(first))
  save().click()
  await nextTick()
  expect(api.updateDraft).toHaveBeenCalledWith(first.id, expect.objectContaining({ title: '新标题', boardId: 'tech' }))
})
