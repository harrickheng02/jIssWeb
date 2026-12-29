import type { ReminderFeedback, ReminderKind, ReminderReason, ReminderStatus } from '@/api/discussionReminders'

export const reminderReasons: Record<ReminderReason, string> = {
  context: '缺少上下文',
  quotation: '引用他人的话',
  disagree: '不同意这次判定',
}

export const reminderFeedback: Record<ReminderFeedback, string> = {
  helpful: '有帮助',
  unhelpful: '没帮助',
}

export const reminderKinds: Record<ReminderKind, string> = {
  personal_attack: '人身攻击',
  heated_language: '言辞过激',
}

export const reminderStatuses: Record<ReminderStatus, string> = {
  active: '已发出',
  requested: '待复核',
  upheld: '已维持',
  withdrawn: '已撤销',
}
