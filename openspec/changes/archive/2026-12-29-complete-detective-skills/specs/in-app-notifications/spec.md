## ADDED Requirements

### Requirement: A public inquiry reaches its recipient

系统 SHALL 在质询帖首次可公开阅读且回应窗口有效时仅通知被提问者，通知可跳转至对应帖子。站内通知 MUST NOT 返回目标标识、内部任务或指认信息。

#### Scenario: Normal publication and reply

- **WHEN** 已购技能的用户发起质询且直接发布
- **THEN** 被提问者可从通知查看问题并回复。第三人回复不能代替被提问者回应

#### Scenario: Review before delivery

- **WHEN** 质询处于待审状态
- **THEN** 审核通过前不得通知，重复通过同一帖不重复通知，已拒绝或过期的任务不补发

#### Scenario: Notification write is interrupted

- **WHEN** 质询帖已公开但通知暂时写入失败
- **THEN** 发帖人仍得到已发布回执，收件人下次读取通知或未读数时补发有效通知，重试不重复发帖、扣次或重置已读

### Requirement: Show a private reward as a system notice

揭露已完成的奖励通知 SHALL 以系统身份呈现，仅通过本人的命中事件获取实际奖励积分。新旧数据均 MUST NOT 透出被指认者账号或内部事件号。

#### Scenario: Earlier release and variable bounty

- **WHEN** 本人读取含旧版操作人字段的已释放奖励通知
- **THEN** 页面显示本人的实际奖励与公开帖子链接，隐藏旧操作人身份。未释放的通知不可见，事件缺失时不得虚构金额
