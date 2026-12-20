import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import type { AxiosResponse } from 'axios'
import {
  adminListBlockedWords,
  adminCreateBlockedWord,
  adminUpdateBlockedWord,
  adminDeleteBlockedWord,
  modelApi,
} from './clients'

vi.mock('@/utils/authRedirect', () => ({
  redirectToLogin: vi.fn().mockResolvedValue(undefined),
}))

const ok = (payload: unknown) => ({ data: { success: true, data: payload } }) as unknown as AxiosResponse

describe('屏蔽词管理 API（#29）', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  it('列表 GET /forum/admin/blocked-words 透传分页、搜索与启用状态筛选', async () => {
    const get = vi.spyOn(modelApi, 'get').mockResolvedValue(ok({
      items: [{ id: 'w1', word: 'spam', isEnabled: true, createdBy: 'mod-1', createdAtUtc: '2026-12-20T00:00:00Z' }],
      totalCount: 1,
      page: 2,
      pageSize: 10,
    }))

    const res = await adminListBlockedWords({ page: 2, pageSize: 10, q: 'spa', isEnabled: true })

    expect(get).toHaveBeenCalledWith('/forum/admin/blocked-words', {
      params: { page: 2, pageSize: 10, q: 'spa', isEnabled: true },
    })
    expect(res.data?.totalCount).toBe(1)
    expect(res.data?.items[0].word).toBe('spam')
  })

  it('新增 POST /forum/admin/blocked-words 发送 word body', async () => {
    const post = vi.spyOn(modelApi, 'post').mockResolvedValue(ok({
      id: 'w1', word: 'spam', isEnabled: true, createdBy: 'mod-1', createdAtUtc: '2026-12-20T00:00:00Z',
    }))

    const res = await adminCreateBlockedWord({ word: 'spam' })

    expect(post).toHaveBeenCalledWith('/forum/admin/blocked-words', { word: 'spam' })
    expect(res.data?.id).toBe('w1')
  })

  it('修改 PATCH /forum/admin/blocked-words/{id} 支持改词与启用状态', async () => {
    const patch = vi.spyOn(modelApi, 'patch').mockResolvedValue(ok({
      id: 'w1', word: 'spam', isEnabled: false, createdBy: 'mod-1', createdAtUtc: '2026-12-20T00:00:00Z',
    }))

    const res = await adminUpdateBlockedWord('w1', { isEnabled: false })

    expect(patch).toHaveBeenCalledWith('/forum/admin/blocked-words/w1', { isEnabled: false })
    expect(res.data?.isEnabled).toBe(false)
  })

  it('删除 DELETE /forum/admin/blocked-words/{id}', async () => {
    const del = vi.spyOn(modelApi, 'delete').mockResolvedValue(ok({ deleted: true }))

    const res = await adminDeleteBlockedWord('w1')

    expect(del).toHaveBeenCalledWith('/forum/admin/blocked-words/w1')
    expect(res.success).toBe(true)
  })

  it('新增 409 返回可展示的 BLOCKED_WORD_CONFLICT 与中文 message，而非裸 Axios 异常', async () => {
    vi.spyOn(modelApi, 'post').mockRejectedValue({
      response: {
        status: 409,
        data: { success: false, code: 'BLOCKED_WORD_CONFLICT', message: '屏蔽词已存在', data: null },
      },
    })

    const res = await adminCreateBlockedWord({ word: 'spam' })

    expect(res.success).toBe(false)
    expect(res.code).toBe('BLOCKED_WORD_CONFLICT')
    expect(res.message).toBe('屏蔽词已存在')
  })

  it('PATCH 400/404 与 DELETE 404 保留服务端错误码和文案', async () => {
    vi.spyOn(modelApi, 'patch').mockRejectedValue({
      response: {
        status: 400,
        data: { success: false, code: 'INVALID_BLOCKED_WORD', message: '屏蔽词不能为空且不超过 64 字符', data: null },
      },
    })
    vi.spyOn(modelApi, 'delete').mockRejectedValue({
      response: {
        status: 404,
        data: { success: false, code: 'BLOCKED_WORD_NOT_FOUND', message: '屏蔽词不存在', data: null },
      },
    })

    const patchRes = await adminUpdateBlockedWord('w1', { word: ' ' })
    const deleteRes = await adminDeleteBlockedWord('missing')

    expect(patchRes.code).toBe('INVALID_BLOCKED_WORD')
    expect(patchRes.message).toBe('屏蔽词不能为空且不超过 64 字符')
    expect(deleteRes.code).toBe('BLOCKED_WORD_NOT_FOUND')
    expect(deleteRes.message).toBe('屏蔽词不存在')
  })
})
