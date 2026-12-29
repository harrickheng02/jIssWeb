## 1. 实施与验证

- [x] 1.1 对注册关闭、用尽、剩余、不限和未知、管理员注册流入降级补组件回归，先验证遗漏。
- [x] 1.2 对周报失败与恢复、权限、重复刷新、轮询及卸载补组件回归，验证原实现。
- [x] 1.3 展示全站名额，隔离区间查询，提供可选的自动刷新并验证。
- [x] 1.4 实际浏览器回归，执行前端类型检查、完整单元测试与生产构建。
- [x] 1.5 对照规格、目标和测试，校验设计与账本。

## 2. 交付

- [x] 2.1 提交并创建 PR。
- [x] 2.2 CI 通过后合并。
- [x] 2.3 归档、同步现行规范和账本，核对规划。

## 验证记录

- 2026-12-27，`npx vitest run src/views/registrationGate.test.ts src/views/arenaDashboardIsolation.test.ts` 在原实现中 9 项失败，含余量 7 和 -1、聚合错误时区间统计消失、重复请求和缺失的可选轮询。修复后 16/16 通过。
- `cd frontend` 后运行 `npx vue-tsc --noEmit -p tsconfig.app.json`、`npx vue-tsc --noEmit -p tsconfig.json`、`npm test` 210/210、`npm run build` 通过。既有 UI 库体积提示仍在。
- Chromium 390 和 1370 像素宽，受控 API 拦截验证 7 个、不限、关闭、用尽与接口失败。注册不可用时不显示指标。管理员查询一次后让周报失败、重试、返回 403，核实无重复查询、日期与结果随 500 保留、拒绝访问后收起。版主在周报故障时无日期入口。无水平溢出或页面异常。
- `CHROMIUM_PATH=/usr/bin/chromium node scripts/e2e/forum.mjs` 在隔离栈复验双账号注册、发帖、举报、处置、审计 CSV、管理员区间报表与退出。未改动注册策略、服务端权限或报表口径。

## 2026-12-29 归档核对

[PR #71](https://github.com/harrickheng02/jIssWeb/pull/71) 已合并至 `master`（`54465ca`），GitHub 检查通过 4/4。已核对规划，无需变更产品事项状态。
