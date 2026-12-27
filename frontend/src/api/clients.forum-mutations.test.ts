import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  modelApi, updateForumPost, updateForumReply, deleteForumPost, deleteForumReply,
  deleteModerationForumPost, deleteModerationForumReply,
} from './clients'

vi.mock('@/utils/authRedirect', () => ({ redirectToLogin: vi.fn() }))
afterEach(() => { vi.restoreAllMocks() })

describe.each([
  ['CONTENT_CHANGED', '内容已发生变化，请刷新后重试'],
  ['TARGET_BUSY', '目标正在处理中，请稍后重试'],
])('论坛编辑和删除冲突 %s', (code, message) => {
  it.each([
    ['编辑帖子', () => updateForumPost('p', { body: '内容' })],
    ['编辑回复', () => updateForumReply('p', 'r', { body: '回复' })],
    ['作者删除帖子', () => deleteForumPost('p')],
    ['详情删除回复', () => deleteForumReply('p', 'r')],
    ['治理删除帖子', () => deleteModerationForumPost('p')],
    ['治理删除回复', () => deleteModerationForumReply('r')],
  ] as const)('%s 保留 409 业务错误', async (_, mutate) => {
    const data = { success: false, code, message }
    const error = { response: { status: 409, data } }
    vi.spyOn(modelApi, 'put').mockRejectedValue(error)
    vi.spyOn(modelApi, 'delete').mockRejectedValue(error)
    await expect(mutate()).resolves.toMatchObject(data)
  })
})
