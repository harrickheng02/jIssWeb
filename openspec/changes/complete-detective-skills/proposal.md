## Why

用户看不到真实库存，扫描可能一次耗尽多份，结算时间字段不匹配，质询缺少通知与回应入口。

## What Changes

- 接通积分消费和中断续跑，修正月度扣减、热身包并发和实际奖励展示。
- 商店显示个人库存。可从讨论选择作者，按次扫描或公开质询。匿名标记须单独确认。
- 质询遵循发帖审核，公开后通知本人，提供期限、回应入口和调度优先级。

## Non-goals

维持现行定价与奖惩，保留原始事件。隐藏指认对象及质询目标。24 小时为回应窗口，不保证自动回应。

## Capabilities

### Modified Capabilities

- arena-skill-shop
- arena-points-events
- arena-aiqi-metric
- arena-silent-accusation
- in-app-notifications

## Impact

涉及 Accounting.Api、Model.Api、Vue 与隔离浏览器验收。更新 accounting、forum、turing-arena、frontend、platform 的 design.md 和账本。隔离计时测试，兼容 Windows 离线验证。页面遵循 forum-tokens.css。
