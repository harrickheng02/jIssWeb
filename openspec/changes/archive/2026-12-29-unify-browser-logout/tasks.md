## 1. 复现与实施

- [x] 1.1 用隔离浏览器和失败测试覆盖两个退出入口及迟到请求。
- [x] 1.2 统一撤销与状态清理，避免旧会话覆盖新身份。
- [x] 1.3 补充本地可复现的浏览器端到端回归和执行说明。

## 2. 验证和审查

- [x] 2.1 验证前端类型、单元测试、生产构建及真实本地浏览器流程。
- [x] 2.2 对照场景、非目标、模块账本、规范与测试审查。
- [x] 2.3 提交并创建 PR。
- [x] 2.4 CI 通过后合并主线。
- [x] 2.5 合并后归档、同步账本并核实 pm-plan 是否需要更新。

## 验证记录

- 起始失败。真实浏览器验证设置退出遗留 Cookie，头像退出遗留服务端会话。通知页离开可能发起无效的已读请求。关闭所有标签再打开治理链接时延迟真实恢复请求 250 毫秒，旧守卫未进入举报队列。补充启动与建立会话的 8 个单元用例、退出与通知页的 4 个组件用例在对应修复前均失败。
- `JISS_TRENDING_BENCH=1 bash scripts/workflow/test-backend.sh` 本机复跑，Model 546、User 48、Report 55、Accounting 28、BFF 34，共 711 通过，0 跳过。首次并行测试曾在 Redis 容器分配端口时冲突，错开浏览器栈后通过。
- `cd frontend` 后运行 `npx vue-tsc --noEmit -p tsconfig.app.json`、`npx vue-tsc --noEmit -p tsconfig.json`、`npm test` 和 `npm run build`。两次类型检查、164 项 Vitest 和生产构建通过。保留既有大包提示。
- `node --test scripts/e2e/stack.test.mjs` 2 项通过。`CHROMIUM_PATH=/usr/bin/chromium npm test --prefix scripts/e2e` 使用两个合成账户，覆盖邮箱验证、发帖、趋势、举报、关闭全部标签后恢复治理页、受理与处置、置顶、审计 CSV、区间报表、两种退出与另一标签页。未连接生产服务、外部邮件和 CAPTCHA。

## 2026-12-29 归档核对

[PR #69](https://github.com/harrickheng02/jIssWeb/pull/69) 已合并至 `master`（`205029f`），GitHub 检查通过 4/4。已核对规划，无需变更产品事项状态。
