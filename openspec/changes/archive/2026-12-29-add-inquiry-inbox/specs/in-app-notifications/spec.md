## ADDED Requirements

### Requirement: Inquiry reminders are independent of notification read state

系统 SHALL 提供从通知页找回收到的质询的入口，已读标记和实际回应状态独立。

#### Scenario: A read notification still needs a response

- **WHEN** 收件人已读通知或批量标为已读
- **THEN** 未回应且仍有效的公开质询仍能从个人列表找到。打开列表不改变任何通知的已读状态

#### Scenario: Repeated approvals

- **WHEN** 待审质询首次公开，同一内容再次审核或投递重试
- **THEN** 未回应且仍有效的质询仅向收件人提供一次通知。重复处理不得重置期限或已读状态。中断期间已按时公开回复的收件人无须再次收到提醒
