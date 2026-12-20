import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createForumPost, createForumReply, modelApi, publishDraft } from './clients'

vi.mock('@/utils/authRedirect', () => ({
  redirectToLogin: vi.fn().mockResolvedValue(undefined),
}))

const duplicateError = {
  response: {
    status: 429,
    data: {
      success: false,
      data: null,
      code: 'DUPLICATE_CONTENT_REJECTED',
      message: '请勿重复提交相同内容',
    },
  },
}

describe('行为信号错误展示（Issue #28）', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  it('发帖 429 DUPLICATE_CONTENT_REJECTED 返回服务端文案而不是抛 Axios 异常', async () => {
    vi.spyOn(modelApi, 'post').mockRejectedValue(duplicateError)

    const res = await createForumPost({ title: '标题', body: '重复正文', boardId: 'general' })

    expect(res.success).toBe(false)
    expect(res.code).toBe('DUPLICATE_CONTENT_REJECTED')
    expect(res.message).toBe('请勿重复提交相同内容')
  })

  it('回复 429 DUPLICATE_CONTENT_REJECTED 返回可展示错误', async () => {
    vi.spyOn(modelApi, 'post').mockRejectedValue(duplicateError)

    const res = await createForumReply('post-1', '重复回复')

    expect(res.success).toBe(false)
    expect(res.code).toBe('DUPLICATE_CONTENT_REJECTED')
    expect(res.message).toBe('请勿重复提交相同内容')
  })

  it('草稿发布 429 DUPLICATE_CONTENT_REJECTED 返回可展示错误并保持失败结果', async () => {
    vi.spyOn(modelApi, 'post').mockRejectedValue(duplicateError)

    const res = await publishDraft('draft-1')

    expect(res.success).toBe(false)
    expect(res.code).toBe('DUPLICATE_CONTENT_REJECTED')
    expect(res.message).toBe('请勿重复提交相同内容')
  })
})
