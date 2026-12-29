import { beforeEach, describe, expect, it, vi } from 'vitest'
import { changeCredential, decideResearch, listAgentAccess, listResearch } from './externalAccess'

const api = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }))
vi.mock('./clients', () => ({ modelApi: api, reportApi: { get: vi.fn() } }))

describe('接入授权 API', () => {
  beforeEach(() => {
    vi.resetAllMocks()
    api.get.mockResolvedValue({ data: { success: true, data: [] } })
    api.post.mockResolvedValue({ data: { success: true, data: { version: 'next' } } })
  })

  it('从站内管理端取人设，写操作只提交版本', async () => {
    expect((await listAgentAccess()).success).toBe(true)
    expect(api.get).toHaveBeenCalledWith('/forum/admin/agent-access')
    for (const action of ['issue', 'rotate', 'revoke'] as const) {
      await changeCredential('id/1', action, 'v1')
      expect(api.post).toHaveBeenLastCalledWith('/forum/admin/agent-access/id%2F1/' + action, { expectedVersion: 'v1' })
    }
  })

  it('申请列表按状态翻页，决策附上当时的状态', async () => {
    await listResearch('approved', 2)
    expect(api.get).toHaveBeenCalledWith('/forum/admin/research-access', { params: { status: 'approved', page: 2, pageSize: 20 } })
    await decideResearch('a/b', 'approve', 'pending')
    expect(api.post).toHaveBeenLastCalledWith('/forum/admin/research-access/a%2Fb/approve', { expectedStatus: 'pending' })
    await decideResearch('id', 'revoke', 'approved')
    expect(api.post).toHaveBeenLastCalledWith('/forum/admin/research-access/id/revoke', { expectedStatus: 'approved' })
  })

  it('按完整申请编号在当前状态下精确查找', async () => {
    const requestId = 'a'.repeat(32)
    await listResearch('pending', 1, requestId)
    expect(api.get).toHaveBeenLastCalledWith('/forum/admin/research-access', {
      params: { status: 'pending', page: 1, pageSize: 20, requestId },
    })
  })

  it.each([[403, 'FORBIDDEN'], [409, 'CHANGED'], [503, 'REQUEST_FAILED']] as const)(
    '只向页面交付安全的错误分类 %i', async (status, code) => {
      api.post.mockRejectedValue({ response: { status, data: { message: 'raw-secret' } } })
      expect(await changeCredential('id', 'rotate', 'v1')).toEqual({ success: false, code })
    },
  )

  it('账号停用和旧版操作给出不同提示', async () => {
    api.post.mockRejectedValue({ response: { status: 409, data: { code: 'AGENT_UNAVAILABLE' } } })
    expect(await changeCredential('id', 'issue', 'none')).toEqual({ success: false, code: 'AGENT_UNAVAILABLE' })
  })
})
