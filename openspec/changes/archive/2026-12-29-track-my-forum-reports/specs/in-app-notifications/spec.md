## ADDED Requirements

### Requirement: Notification links to a reporter's own progress

受理和结案通知 SHALL 在现有摘要、原帖入口和单条已读操作之外提供安全的本人进度入口。

#### Scenario: Follow an acknowledged or closed notification

- **WHEN** 收件人打开受理或结案提醒
- **THEN** 只有仍存在且属于收件人的可用举报才允许链接到本人进度。原帖移除不妨碍读取本人进度
- **AND** 选择进度只标记这一条通知已读。其他类型、其他人的举报、已清理或未揭露的举报不提供进度编号

#### Scenario: Restricted content or notification delivery failure

- **WHEN** 处理不可公开的内容或提醒投递失败
- **THEN** 新提醒不采集非公开标题。投递失败不影响已经保存的举报进度，本人仍可从个人中心查询
