## Why

用户读完通知后缺少集中找回质询和核对回应期限的入口。质询目前从提交起计时，排队复审可能耗尽整段回应期。到期后在原帖参与讨论还会被记作已按时回应。

## What Changes

- 从个人中心和通知页打开收到的质询，按进行中、已回应、已到期分页，展示问题摘要和截止时间。仅在可回应时直达原帖回复框。
- 新质询审核通过后开始 24 小时回应期。以收件人实际提交回复的时间判断是否按时，待审回复通过后才计入。有效质询不因原帖创建较早而失去调度机会。

## Non-goals

不向发起者、其他账号或管理员公开收件人名单和回应状态。不引入新奖惩、站外提醒或自动回复，不更改购买、审核和调度配额。

## Capabilities

### Modified Capabilities

- arena-skill-shop
- in-app-notifications

## Impact

Model.Api 增加本人只读查询并校准公开、复审和调度路径。Vue 复用现有鉴权客户端与 forum-tokens.css。更新 turing-arena、forum、frontend 的 design.md 与账本。无需调整 User.Api 或 Accounting.Api。
