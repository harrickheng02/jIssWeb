import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createApp, h, nextTick } from 'vue'
import { createRouter, createMemoryHistory, RouterView } from 'vue-router'
import { createPinia, disposePinia } from 'pinia'
import { ElButton } from 'element-plus'
import { useAuthStore } from '@/stores/auth'
import ModerationAccessView from './ModerationAccessView.vue'

const api = vi.hoisted(() => ({
  listAgentAccess: vi.fn(), changeCredential: vi.fn(), listResearch: vi.fn(), decideResearch: vi.fn(),
}))
vi.mock('@/api/externalAccess', () => api)

const token = (sub: string, forumRole = 'admin') => 'x.' + btoa(JSON.stringify({ sub, forumRole })) + '.sig'
const ok = (data: unknown) => ({ success: true, data })
const failed = (code = 'REQUEST_FAILED') => ({ success: false, code })
const agent = (enabled = false, state = 'active') => ({
  nickname: '远山', agentUserId: 'u1', personaId: 'agent-1', enabled, state,
  changedAtUtc: null, version: enabled ? 'v1' : 'none',
})
const code = 'jag1_' + 'a'.repeat(43)
const receipt = { version: 'new-version', enabled: true, credential: code, changedAtUtc: '2026-05-01T00:00:00Z' }
const application = (status = 'pending', name = '访客甲') => ({
  requestId: 'a'.repeat(32), status, displayName: name, requestedAtUtc: '2026-05-01T00:00:00Z', decidedAtUtc: null,
})
const page = (items: unknown[], totalCount = items.length) => ok({ items, totalCount, page: 1, pageSize: 20 })
const flush = () => new Promise<void>(resolve => setTimeout(resolve, 0))
function deferred(target: ReturnType<typeof vi.fn>) {
  let finish!: (value: unknown) => void
  target.mockReturnValueOnce(new Promise(resolve => { finish = resolve }))
  return finish
}
let cleanup: (() => void) | undefined
beforeEach(() => {
  vi.resetAllMocks()
  api.listAgentAccess.mockResolvedValue(ok([agent()]))
  api.changeCredential.mockResolvedValue(ok(receipt))
  api.listResearch.mockResolvedValue(page([application()]))
  api.decideResearch.mockResolvedValue(ok({ status: 'approved' }))
})
afterEach(() => {
  cleanup?.()
  cleanup = undefined
  vi.unstubAllGlobals()
  localStorage.clear()
  sessionStorage.clear()
})

async function mount(query = '', role = 'admin') {
  const root = document.createElement('div')
  document.body.appendChild(root)
  const pinia = createPinia()
  const app = createApp({ render: () => h(RouterView) }).use(pinia)
  const auth = useAuthStore(pinia)
  auth.applyAuthSession(token('op', role))
  const router = createRouter({ history: createMemoryHistory(), routes: [
    { path: '/moderation/access', name: 'moderation-access', component: ModerationAccessView },
    { path: '/other', name: 'away', component: { render: () => null } },
  ] })
  app.component('el-button', ElButton)
  await router.push('/moderation/access' + query)
  app.use(router)
  app.mount(root)
  cleanup = () => { app.unmount(); root.remove(); disposePinia(pinia) }
  await flush()
  const button = (text: string) => {
    const b = [...root.querySelectorAll('button')].find(b => b.textContent?.trim() === text)
    expect(b, text).toBeDefined()
    return b!
  }
  const click = async (text: string) => { button(text).click(); await flush() }
  const key = () => root.querySelector('textarea')?.value
  return { root, auth, router, button, click, key }
}

describe('治理工作台接入授权', () => {
  it('绑定指定账号，确认后只显示一次，不写浏览器存储', async () => {
    const { root, click, key } = await mount()
    expect(root.textContent).toContain('远山')
    expect(root.textContent).toContain('agent-1')
    expect(api.listResearch).not.toHaveBeenCalled()
    await click('开通凭证')
    expect(api.changeCredential).not.toHaveBeenCalled()
    await click('取消')
    await click('开通凭证')
    await click('确认开通')
    expect(api.changeCredential).toHaveBeenCalledWith('u1', 'issue', 'none')
    expect(key()).toBe(code)
    expect(JSON.stringify(localStorage) + JSON.stringify(sessionStorage)).not.toContain(code)
    expect(root.textContent).toContain('仅显示一次')
    await click('已保存，关闭')
    expect(key()).toBeUndefined()
    expect(root.textContent).toContain('轮换凭证')
    await click('撤销凭证')
    api.changeCredential.mockResolvedValueOnce(ok({ ...receipt, enabled: false, credential: undefined }))
    await click('确认撤销')
    expect(api.changeCredential).toHaveBeenLastCalledWith('u1', 'revoke', 'new-version')
    expect(root.textContent).toContain('开通凭证')
  })

  it('明文关闭时清空，复制失败可以手动选择', async () => {
    const { root, key, click } = await mount()
    await click('开通凭证')
    await click('确认开通')
    vi.stubGlobal('navigator', { clipboard: { writeText: vi.fn().mockRejectedValue(new Error('blocked')) } })
    await click('复制凭证')
    expect(root.textContent).toContain('手动复制')
    expect(key()).toBe(code)
    window.dispatchEvent(new Event('pagehide'))
    await nextTick()
    expect(key()).toBeUndefined()
  })

  it('禁用旧人设的开通操作，筛选可恢复', async () => {
    api.listAgentAccess.mockResolvedValue(ok([agent(false, 'archived')]))
    const { root } = await mount()
    expect(root.textContent).toContain('已归档')
    expect(root.textContent).not.toContain('开通凭证')
    const search = root.querySelector<HTMLInputElement>('input[type=search]')!
    search.value = '不存在'
    search.dispatchEvent(new Event('input'))
    await nextTick()
    expect(root.textContent).toContain('未找到')
    search.value = ''
    search.dispatchEvent(new Event('input'))
    await nextTick()
    expect(root.textContent).toContain('远山')
  })

  it('同一版本的轮换只能提交一次，旧页面冲突后重查', async () => {
    api.listAgentAccess.mockResolvedValueOnce(ok([agent(true)]))
    const finish = deferred(api.changeCredential)
    const { root, button, click, key } = await mount()
    await click('轮换凭证')
    const confirm = button('确认轮换')
    confirm.click()
    confirm.click()
    await nextTick()
    expect(api.changeCredential).toHaveBeenCalledTimes(1)
    expect(api.changeCredential).toHaveBeenCalledWith('u1', 'rotate', 'v1')
    finish(failed('CHANGED'))
    await flush()
    expect(api.listAgentAccess).toHaveBeenCalledTimes(2)
    expect(root.textContent).toContain('已变化')
    expect(key()).toBeUndefined()
  })

  it('发放回执不确定时提示重查，不能伪造成功', async () => {
    api.changeCredential.mockResolvedValueOnce(failed())
    const { root, click, key } = await mount()
    await click('开通凭证')
    await click('确认开通')
    expect(root.textContent).toContain('未能确认')
    expect(key()).toBeUndefined()
    expect(root.textContent).not.toContain('开通成功')
  })

  it('加载失败可重试，账号状态不可用时说明原因', async () => {
    api.listAgentAccess.mockResolvedValueOnce(failed())
    api.changeCredential.mockResolvedValueOnce(failed('AGENT_UNAVAILABLE'))
    const { root, click } = await mount()
    await click('重试')
    await click('开通凭证')
    await click('确认开通')
    expect(root.textContent).toContain('账号不可用')
  })

  it('普通成员无管理入口，失去权限后撤下已显示的明文', async () => {
    const { auth, root, click, key } = await mount('', 'member')
    expect(api.listAgentAccess).not.toHaveBeenCalled()
    auth.applyAuthSession(token('op'), true)
    await flush()
    await click('开通凭证')
    await click('确认开通')
    expect(key()).toBe(code)
    auth.applyAuthSession(token('op', 'moderator'), true)
    await flush()
    expect(key()).toBeUndefined()
    expect(root.textContent).not.toContain('远山')
  })

  it('切换登录后丢弃上个账号迟到的密钥', async () => {
    const finish = deferred(api.changeCredential)
    const { auth, click, key } = await mount()
    await click('开通凭证')
    await click('确认开通')
    auth.applyAuthSession(token('op2'))
    await flush()
    finish(ok(receipt))
    await flush()
    expect(key()).toBeUndefined()
    expect(api.listAgentAccess).toHaveBeenCalledTimes(2)
  })

  it('批准须核对申请编号，授权后重查并显示空态', async () => {
    const { root, click } = await mount('?panel=research')
    expect(api.listAgentAccess).not.toHaveBeenCalled()
    expect(api.listResearch).toHaveBeenCalledWith('pending', 1)
    expect(root.textContent).toContain('访客甲')
    expect(root.textContent).toContain('a'.repeat(32))
    await click('批准')
    api.listResearch.mockResolvedValue(page([]))
    await click('确认批准')
    expect(api.decideResearch).toHaveBeenCalledWith('a'.repeat(32), 'approve', 'pending')
    expect(root.textContent).toContain('暂无')
  })

  it('失效的审批动作不提示成功，撤销依赖已批准的状态', async () => {
    api.decideResearch.mockResolvedValueOnce(failed('CHANGED'))
    const { root, click } = await mount('?panel=research')
    await click('不批准')
    await click('确认不批准')
    expect(root.textContent).toContain('已变化')
    api.listResearch.mockResolvedValueOnce(page([application('approved')]))
    await click('已授权')
    await click('撤销授权')
    await click('确认撤销')
    expect(api.decideResearch).toHaveBeenLastCalledWith('a'.repeat(32), 'revoke', 'approved')
  })

  it('筛选和翻页后舍弃旧请求，末页为空时收回上一页', async () => {
    const finish = deferred(api.listResearch)
    const { root, click } = await mount('?panel=research')
    api.listResearch.mockResolvedValueOnce(page([application('approved', '访客乙')], 21))
    await click('已授权')
    finish(page([application()]))
    await flush()
    expect(root.textContent).not.toContain('访客甲')
    expect(root.textContent).toContain('访客乙')
    api.listResearch.mockResolvedValueOnce(page([], 20)).mockResolvedValueOnce(page([application('approved', '访客丙')], 20))
    await click('下一页')
    expect(api.listResearch).toHaveBeenCalledWith('approved', 2)
    expect(api.listResearch).toHaveBeenLastCalledWith('approved', 1)
    expect(root.textContent).toContain('访客丙')
  })

  it('改编号即取消旧审批，只有完整编号才能在当前状态查询，清除后回到第一页', async () => {
    const { root, click, router } = await mount('?panel=research')
    await click('批准')
    const search = root.querySelector<HTMLInputElement>('input[type=search]')!
    const fill = async (text: string) => {
      search.value = text
      search.dispatchEvent(new Event('input'))
      await flush()
    }
    await fill('bad')
    expect(root.textContent).not.toContain('确认批准')
    expect(root.textContent).not.toContain('访客甲')
    expect(root.textContent).toContain('32 位')
    expect(api.listResearch).toHaveBeenCalledTimes(1)

    const first = deferred(api.listResearch)
    await fill('A'.repeat(32))
    expect(api.listResearch).toHaveBeenLastCalledWith('pending', 1, 'a'.repeat(32))
    const second = 'b'.repeat(32)
    api.listResearch.mockResolvedValueOnce(page([{ ...application('pending', '访客乙'), requestId: second }]))
    await fill(' ' + second + ' ')
    first(page([application()]))
    await flush()
    expect(api.listResearch).toHaveBeenLastCalledWith('pending', 1, second)
    expect(root.textContent).toContain('访客乙')
    expect(root.textContent).not.toContain('访客甲')
    expect(router.currentRoute.value.fullPath).not.toContain(second)
    api.listResearch.mockResolvedValueOnce(page([]))
    await click('已授权')
    expect(api.listResearch).toHaveBeenLastCalledWith('approved', 1, second)
    expect(root.textContent).toContain('没有匹配')
    await click('清除编号')
    expect(api.listResearch).toHaveBeenLastCalledWith('approved', 1)
    expect(search.value).toBe('')
    expect(api.decideResearch).not.toHaveBeenCalled()
  })

  it('旧服务忽略编号时不显示不相符的审批操作', async () => {
    const { root } = await mount('?panel=research')
    const search = root.querySelector<HTMLInputElement>('input[type=search]')!
    search.value = 'b'.repeat(32)
    search.dispatchEvent(new Event('input'))
    await flush()
    expect(root.textContent).not.toContain('访客甲')
    expect(root.textContent).toContain('请刷新')
    expect(root.querySelector('article')).toBeNull()
  })

  it('切换账号不沿用研究记录，失去权限不重试请求', async () => {
    const { auth, root } = await mount('?panel=research')
    api.listResearch.mockResolvedValueOnce(page([]))
    auth.applyAuthSession(token('other'))
    await flush()
    expect(root.textContent).not.toContain('访客甲')
    auth.applyAuthSession(token('other', 'member'), true)
    await flush()
    expect(api.listResearch).toHaveBeenCalledTimes(2)
  })
})
