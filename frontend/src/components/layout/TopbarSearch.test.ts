import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { createApp, h, nextTick, ref } from 'vue'
import { createMemoryHistory, createRouter } from 'vue-router'
import { ElIcon, ElInput } from 'element-plus'
import TopbarSearch from './TopbarSearch.vue'

let unmount: (() => void) | undefined
beforeEach(() => { vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] }) })
afterEach(() => {
  unmount?.()
  unmount = undefined
  vi.useRealTimers()
})

async function mount(path: string) {
  const stub = { render: () => null }
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { name: 'home', path: '/', component: stub },
      { name: 'post-detail', path: '/posts/:id', component: stub },
    ],
  })
  await router.push(path)
  const root = document.createElement('div')
  const shown = ref(true)
  const app = createApp({ render: () => shown.value ? h(TopbarSearch) : null }).use(router).use(ElInput).use(ElIcon)
  app.mount(root)
  unmount = () => app.unmount()
  await nextTick()
  const input = root.querySelector('input')!
  const type = async (value: string) => {
    input.value = value
    input.dispatchEvent(new Event('input'))
    await nextTick()
  }
  return { root, input, type, router, shown }
}

it.each(['切到详情', '销毁组件'])('%s 后挂起的搜索不能跳回首页', async action => {
  const { type, router, shown } = await mount('/posts/A')
  await type('即将过期')
  if (action === '切到详情') await router.push('/posts/B')
  else { shown.value = false; await nextTick() }
  await vi.advanceTimersByTimeAsync(500)
  expect(router.currentRoute.value.fullPath).toBe(action === '切到详情' ? '/posts/B' : '/posts/A')
})

it('连续输入合并为一次，回车立即提交并在当前首页保留标签', async () => {
  const { input, type, router } = await mount('/?tag=vue')
  const change = vi.fn()
  router.afterEach(change)
  await type('new')
  await vi.advanceTimersByTimeAsync(200)
  await type(' news ')
  await vi.advanceTimersByTimeAsync(200)
  expect(change).not.toHaveBeenCalled()
  input.dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter', bubbles: true }))
  await vi.advanceTimersByTimeAsync(0)
  expect(router.currentRoute.value.query).toEqual({ tag: 'vue', q: 'news' })
  await vi.advanceTimersByTimeAsync(500)
  expect(change).toHaveBeenCalledTimes(1)
  await type('')
  await vi.advanceTimersByTimeAsync(300)
  expect(router.currentRoute.value.query).toEqual({ tag: 'vue' })
})

it('空白输入不会从详情跳走，带名称的搜索按钮可立即提交', async () => {
  const { type, root, router } = await mount('/posts/A')
  await type(' ')
  await vi.advanceTimersByTimeAsync(300)
  expect(router.currentRoute.value.path).toBe('/posts/A')
  await type('keyword')
  root.querySelector<HTMLButtonElement>('button[aria-label="搜索"]')!.click()
  await vi.advanceTimersByTimeAsync(0)
  expect(router.currentRoute.value.fullPath).toBe('/?q=keyword')
})

it('进入慢加载路由后，旧搜索计时器不能取消新导航', async () => {
  const { type, router } = await mount('/posts/A')
  let release!: () => void
  const gate = new Promise<void>(resolve => { release = resolve })
  router.beforeResolve(to => to.path === '/posts/B' ? gate : undefined)
  await type('即将过期')
  const navigation = router.push('/posts/B')
  await vi.advanceTimersByTimeAsync(500)
  release()
  await navigation
  expect(router.currentRoute.value.fullPath).toBe('/posts/B')
})
