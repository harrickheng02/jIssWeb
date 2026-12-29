## Why

[图灵场产品文档](../../../../docs/PRD-turing-arena.md)要求 AI 版主在低度违规时主动警告，保留运营者撤销权并记录反馈。用户确认仅私下提醒作者，可反馈、申请复核，不计入账号处罚。

## What Changes

- 在现有分类器中区分人身攻击与过激言辞，沿用一次调用、限额与超时。独立开关默认关闭。
- 内容成功公开后向作者发送交流提醒。通知中心可反馈、申请复核并查看结果。
- 治理工作台按板块查看提醒和反馈，可维持或一键撤销。记录决定和作者反应，支持中断恢复。

## Non-goals

不改变原有严重违规复审和账号警告，不禁言、删帖、扣分或公开标记作者。不公开 AI 版主身份，不提供研究数据下载，不开启线上模型。

## Capabilities

### New Capabilities

- forum-discussion-reminders

### Modified Capabilities

- forum-ai-moderator
- in-app-notifications
- forum-soft-delete
- forum-moderation-audit-feed

## Impact

Model.Api 负责分类、提醒、复核和审计。User.Api 处罚及其他服务不变。更新 forum 与 frontend 设计和账本，Vue 继续使用 forum-tokens.css。
