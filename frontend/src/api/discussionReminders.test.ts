import { beforeEach, describe, expect, it, vi } from 'vitest'
import { decideReminder, listDiscussionReminders, reactToReminder } from './discussionReminders'

const api = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn() }))
vi.mock('./clients', () => ({ modelApi: api }))

describe('交流提醒接口', () => {
  beforeEach(() => {
    vi.resetAllMocks()
    api.post.mockResolvedValue({ data: { success: true } })
    api.get.mockResolvedValue({ data: { success: true } })
  })

  it('作者只提交选项，运营者需携带页面显示的状态', async () => {
    await reactToReminder('a/b', { type: 'feedback', value: 'helpful' })
    await reactToReminder('a/b', { type: 'request-review', reason: 'context' })
    await decideReminder('a/b', 'withdraw', 'upheld')
    await decideReminder('a/b', 'uphold', 'requested')
    expect(api.post.mock.calls).toEqual([
      ['/forum/reminders/a%2Fb/feedback', { value: 'helpful' }],
      ['/forum/reminders/a%2Fb/request-review', { reason: 'context' }],
      ['/mod/reminders/a%2Fb/withdraw', { expectedStatus: 'upheld' }],
      ['/mod/reminders/a%2Fb/uphold', { expectedStatus: 'requested' }],
    ])
    await listDiscussionReminders('withdrawn', 2, 20)
    expect(api.get).toHaveBeenCalledWith('/mod/reminders', { params: { status: 'withdrawn', page: 2, pageSize: 20 } })
  })

  it('冲突、访问范围变化和服务错误的响应不包含底层异常', async () => {
    for (const [status, expected] of [[409, 'REMINDER_CHANGED'], [404, 'NOT_FOUND'], [403, 'FORBIDDEN'], [500, 'REQUEST_FAILED']]) {
      api.post.mockRejectedValueOnce({ response: { status, data: { message: 'private error detail' } } })
      expect(await decideReminder('a', 'withdraw', 'active')).toEqual({ success: false, code: expected })
    }
    api.post.mockRejectedValueOnce({ response: { status: 409, data: { code: 'TARGET_UNAVAILABLE' } } })
    expect(await decideReminder('b', 'uphold', 'requested')).toEqual({ success: false, code: 'TARGET_UNAVAILABLE' })
  })
})
