import { modelApi, type ApiResult } from './clients'

export type ReminderStatus = 'active' | 'requested' | 'upheld' | 'withdrawn'
export type ReminderFilter = ReminderStatus | 'all'
export type ReminderKind = 'personal_attack' | 'heated_language'
export type ReminderFeedback = 'helpful' | 'unhelpful'
export type ReminderReason = 'context' | 'quotation' | 'disagree'
export type ReminderReaction =
  | { type: 'feedback'; value: ReminderFeedback }
  | { type: 'request-review'; reason: ReminderReason }

export interface DiscussionReminder {
  kind: ReminderKind
  status: ReminderStatus
  contentState: 'current' | 'changed' | 'unavailable'
  feedback?: ReminderFeedback | null
  feedbackAtUtc?: string | null
  reviewReason?: ReminderReason | null
  requestedAtUtc?: string | null
  decidedAtUtc?: string | null
  outcome?: 'upheld' | 'withdrawn'
}

export interface ModerationReminder extends DiscussionReminder {
  id: string
  createdAtUtc: string
  board: string
  targetType: 'post' | 'reply'
  postId: string | null
  replyId: string | null
  title: string
  body: string
  confidence: number
}

export interface ReminderPage {
  items: ModerationReminder[]
  totalCount: number
  page: number
  pageSize: number
}

async function request<T>(call: () => Promise<{ data: ApiResult<T> }>): Promise<ApiResult<T>> {
  try {
    return (await call()).data
  } catch (error) {
    const response = (error as { response?: { status: number; data?: { code?: string } } })?.response
    const status = response?.status
    if (status === 409) {
      return { success: false, code: response?.data?.code === 'TARGET_UNAVAILABLE' ? 'TARGET_UNAVAILABLE' : 'REMINDER_CHANGED' }
    }
    return { success: false, code: status === 404 ? 'NOT_FOUND' : status === 403 ? 'FORBIDDEN' : 'REQUEST_FAILED' }
  }
}

export function reactToReminder(id: string, reaction: ReminderReaction) {
  const url = '/forum/reminders/' + encodeURIComponent(id)
  const body = reaction.type === 'feedback' ? { value: reaction.value } : { reason: reaction.reason }
  return request<Omit<DiscussionReminder, 'contentState'>>(() => modelApi.post(url + '/' + reaction.type, body))
}

export function listDiscussionReminders(status: ReminderFilter, page: number, pageSize: number) {
  return request<ReminderPage>(() => modelApi.get('/mod/reminders', { params: { status, page, pageSize } }))
}

export function decideReminder(id: string, action: 'uphold' | 'withdraw', expectedStatus: Exclude<ReminderStatus, 'withdrawn'>) {
  const url = '/mod/reminders/' + encodeURIComponent(id) + '/' + action
  return request<{ id: string; status: 'upheld' | 'withdrawn' }>(() => modelApi.post(url, { expectedStatus }))
}
