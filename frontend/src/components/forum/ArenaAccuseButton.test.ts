import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick, ref } from 'vue'
import { createPinia, disposePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import ArenaAccuseButton from './ArenaAccuseButton.vue'

const { confirm, success, submit } = vi.hoisted(() => ({ confirm: vi.fn(), success: vi.fn(), submit: vi.fn() }))
vi.mock('element-plus', () => ({ ElMessageBox: { confirm }, ElMessage: { success } }))
vi.mock('@/api/arena', () => ({ accuseUser: submit }))
vi.mock('@/api/clients', () => ({ getMe: async () => ({ success: false }) }))
const token = (sub: string) => 'x.' + btoa(JSON.stringify({ sub })) + '.sig'
const author = ref('writer')
const open = ref(true)
const root = document.createElement('div')
const click = () => root.querySelector('button')!.click()
let setup: ReturnType<typeof createPinia>
let auth: ReturnType<typeof useAuthStore>
let app: ReturnType<typeof createApp>

function hold(mock: ReturnType<typeof vi.fn>) {
  let finish!: () => void
  mock.mockReturnValue(new Promise<void>(resolve => { finish = resolve }))
  return finish
}

beforeEach(() => {
  vi.resetAllMocks()
  setup = createPinia()
  auth = useAuthStore(setup)
  auth.applyAuthSession(token('reader'))
  author.value = 'writer'
  open.value = true
  app = createApp({ render: () => open.value ? h(ArenaAccuseButton, { authorId: author.value }) : null })
  app.use(setup).mount(root)
})
afterEach(() => {
  app.unmount()
  disposePinia(setup)
  localStorage.clear()
  sessionStorage.clear()
})

describe('主动匿名标记', () => {
  it.each(['切换到另一账号', '重新登录', '更换作者', '关闭弹窗'])('%s 后不能继续旧确认', async mode => {
    const approve = hold(confirm)
    click()
    if (mode === '关闭弹窗') open.value = false
    else if (mode === '更换作者') author.value = 'another'
    else auth.applyAuthSession(token(mode === '重新登录' ? 'reader' : 'someone'))
    await nextTick()
    approve()
    await nextTick()
    expect(submit).not.toHaveBeenCalled()
    expect(success).not.toHaveBeenCalled()
  })

  it('取消后可以再试，重复点击不会发出重复的确认和提交，续签令牌保持原会话', async () => {
    confirm.mockRejectedValueOnce('cancel')
    click()
    await nextTick()
    await vi.waitFor(() => expect(root.querySelector('button')?.disabled).toBe(false))
    expect(submit).not.toHaveBeenCalled()
    const approve = hold(confirm)
    click()
    click()
    auth.applyAuthSession(token('reader') + '2', true)
    approve()
    await nextTick()
    await nextTick()
    expect(confirm).toHaveBeenCalledTimes(2)
    expect(submit).toHaveBeenCalledExactlyOnceWith('writer')
    expect(success).toHaveBeenCalledExactlyOnceWith('已收到你的反馈')
  })

  it('提交完成前离开，不在其他页面显示回执', async () => {
    const finish = hold(submit)
    click()
    await nextTick()
    expect(submit).toHaveBeenCalledTimes(1)
    open.value = false
    await nextTick()
    finish()
    await nextTick()
    expect(success).not.toHaveBeenCalled()
  })

  it('自己、空对象及访客无入口', async () => {
    author.value = 'reader'
    await nextTick()
    expect(root.querySelector('button')).toBeNull()
    author.value = ''
    await nextTick()
    expect(root.querySelector('button')).toBeNull()
    author.value = 'writer'
    auth.clearAuth()
    await nextTick()
    expect(root.querySelector('button')).toBeNull()
  })
})
