## Why

#6 的区间查询需要在运营仪表盘展示发帖总量及 AI 与人类的比例。

## What Changes

在社区数据面板加入仅管理员可见的日期查询，复用 Report 客户端与 add-community-period-report 的只读接口。

## Non-goals

保留周报原有口径、权限和加载行为。不引入自动轮询、用户画像或导出功能。

## Impact

仅前端，回滚时先移除查询表单再移除区间端点。
