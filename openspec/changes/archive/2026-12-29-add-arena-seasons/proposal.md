## Why

侦探只能核对单笔收支，无法分清赛季成绩和当前能花的积分。此前周揭露写出事件后，账务也可能早于公开处理。按 V1.0 规划增加月赛季和季度清算，并按用户确认保留可消费余额。

## What Changes

- 登录后从个人中心查看月赛季与季度战绩、本人得失分、匿名同分名次和季度分月明细，可回看往期。
- 季末归档战绩，下季独立计分。历史补记仍归原期，不重复入账。
- 账务领取指认积分前核对原周揭露已发布且全部投递完成，保留未就绪事件供续跑。归档复核明确了发布与完成投递之间的恢复条件。
- 按原参与者、悬赏和计分期恢复中断的周揭露，核对事件、帖子和收件人后补齐未完成的投递。自白检查未通过则保留原批次到下次揭露。

## Non-goals

不额外奖惩、清空余额、变更月度衰减或技能库存。不按积分修改论坛排序。不公布侦探、指认对象、未揭露身份或个人钱包。不引入强制揭露、LLM 纪念文章和对外导出。

## Capabilities

### New Capabilities

- arena-seasons

### Modified Capabilities

- arena-weekly-reveal
- forum-personal-center

## Impact

Accounting.Api 增加登录查询和归档任务。Model.Api 增加原批次恢复，账务只读原揭露状态，保留积分事件契约。Vue 延续 forum-tokens.css。更新 accounting、turing-arena、frontend 的设计、账本与回归用例。
