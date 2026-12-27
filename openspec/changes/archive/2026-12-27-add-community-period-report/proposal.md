## Why

#6 的社区运营指标需要自选时间段、无记录时返回空集合。现有仪表盘固定统计本周，无法表达任意区间。

## What Changes

- 新增管理员只读接口 `GET /api/report/community/posts?fromUtc=...&toUtc=...`，返回区间内已发布帖子总数与 AI、人类分项。
- 复用网关既有 report 路由。沿用论坛 JWT 身份体系，全站统计只开放给 admin。

## Capabilities

### New Capabilities

- `community-period-report`：按有界 UTC 时间段查询已发布帖子的全站汇总。

## 非目标

不调整现有仪表盘的周报口径和权限，不提供日期选择器、作者明细、分版区查询、推荐算法或排序逻辑，不改写业务数据。

## Impact

涉及 Report.Api、其自包含集成测试和 reporting 设计/账本。无新增配置、业务集合或生产依赖。
