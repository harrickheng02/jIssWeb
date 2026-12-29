## 1. 业务实现与验证

- [x] 1.1 复现同号并发、重放、旧请求、跨账号使用同号和订单冲突，修复重复扣款。
- [x] 1.2 验证扣款后中断、明确拒绝、补记流水、重启恢复和消费后重试。
- [x] 1.3 实现本人订单核对和稳定分页，验证权限、隐私、原金额和旧库存兼容。
- [x] 1.4 接通商店确认、结果不明时的核对和原单重试，验证会话切换。
- [x] 1.5 实现购买记录、处理状态和已用标记，覆盖空数据、失败恢复和翻页。
- [x] 1.6 通过隔离浏览器验证真实购买、回执丢失、原单去重、按次核销与双账号隔离。
- [x] 1.7 完成 change-review，复核设计、delta 规格和实现，运行完整回归、构建及流程校验，记录证据。

## 交付评审修正（2026-12-29）

- [x] 核对缺失内部发货编号的异常订单仍拒绝补写。

已运行 `SkillOrderTests`。以缺少内部编号且已标为预留的原始记录连续重试两次，余额不变且无新增流水或库存。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 提交 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 及验证证据。
- [x] 2.3 核对 CI 及评审。
- [x] 2.4 合并到 master。
- [x] 2.5 合并后归档、更新主规范和模块账本，核对 pm-plan 及 Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

- 对照[侦探技能商店](../../../specs/arena-skill-shop/spec.md)和[本次增量](./specs/arena-skill-shop/spec.md)核对余额、单价、可重复购买、一次性使用、公开信息边界和护盾核销。价格仍为 30、50、80 分。旧请求可省略订单号，旧库存可以使用，缺少原凭证的支出仍查积分明细。
- [账务](../../../../docs/modules/accounting/design.md)持有扣款、库存、补发和本人查询。共享库存中预留项仍不可使用，Model.Api 按原有方式核销。购买记录不含对象、内部发货键、指认或帖子。管理员不享有他人购买记录的查询权。
- [前端](../../../../docs/modules/frontend/design.md)只在用户操作后提交购买。等待发放时的自动查询不会购买。跨账号、作者切换、其他设备同款订单和同一账号续期分别验证。未修改定时衰减、奖惩或质询发帖行为。
- 复核中发现前一笔已发货但清理失败时，下一笔会重复尝试清理直到超时。现向下一笔返回 `ORDER_PENDING`，保留原余额，恢复后才可提交。另发现不同身份的静默恢复复用了会话标记，已修正。上述约束已写入[设计](./design.md)和验收场景。

## 验证证据（2026-12-29，本机 Windows）

| 范围 | 命令或用例 | 实际结果 |
| --- | --- | --- |
| 先复现再修复 | [账务订单](../../../../backend/tests/JIssWeb.Accounting.Api.Tests/SkillOrderTests.cs) | 16 个同号并发原本把 600 分扣到 120 分，现为 570 分，只有一份库存和一笔流水。异号仍可分别购买。余额只有 300 分时 20 次独立扫描购买仅成功 10 次 |
| 实际数据库异常 | 同号重放和并发补发，临时 MongoDB 限制流水、激活或清理写入 | 以原余额补记。已使用的技能不会复活，拒绝预留只补回一次。无效发货编号不影响其他用户。个人记录按时间和订单号翻页，同时间和中途新增均不重漏原记录 |
| 前端异常场景 | [商店](../../../../frontend/src/views/skillShop.test.ts)、[账务客户端](../../../../frontend/src/api/accounting.test.ts)、[身份恢复](../../../../frontend/src/stores/auth.test.ts) | 初轮 10 项失败，修复后通过。另覆盖异常日期、待发期间页面隐藏、确认框和草稿保留、原单恢复、会话变化、翻页失败和跨页重试 |
| .NET 构建和发布 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo`，对 Accounting.Api 执行 `dotnet publish --no-restore -c Release` 至临时目录 | 解决方案 0 警告、0 错误，Release 构建成功 |
| 后端全量 | Git Bash 运行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh` | Model 803、User 92、Report 57、Accounting 62、BFF 34，共 1,048 项通过，0 跳过，含 Redis 和十万帖基准 |
| 前端全量 | 在 frontend 运行 `npm test -- --maxWorkers=4`、`npx vue-tsc --noEmit -p tsconfig.json` 和 `npx vue-tsc --noEmit -p tsconfig.app.json` | 42 个文件，418 项通过，0 跳过，两套类型检查均通过 |
| 前端生产构建 | 在 frontend 运行 `npm run build -- --manifest` 和 `node ../scripts/workflow/measure-home.mjs dist` | 构建成功，首页 28 个 JS 和 CSS 资源合计 gzip 301,275 字节 |
| [双账号 Chromium](../../../../scripts/e2e/skills.mjs) | `npm test --prefix scripts/e2e` | 第一次购买同号送达两次再丢弃响应，第二次送达前断线、重开后确认原单。护盾流水拒写后自动补发一次。四笔购买、三份已使用、余一次扫描，含两次误判后余额 105 分，积分明细 11 条。320 像素展开订单号未溢出。另一账号无记录，查询原订单返回 404 |
| 离线脚本 | `node --test scripts/workflow/test-backend.test.mjs scripts/workflow/pull-test-images.test.mjs scripts/e2e/stack.test.mjs scripts/github-sync/milestones.test.mjs` | 24 项通过 |
| 规范和流程 | `openspec validate recover-detective-orders --strict`、`openspec validate --all --strict`、`npm run workflow:check`、`npm run workflow:test` 和 `git diff --check` | 75 项严格校验和 11 项流程测试通过，7 个模块、3 个活动变更，117 个未跟踪文本文件及已跟踪差异空白检查通过 |

首次启动隔离浏览器栈时 Vite 提前退出，单独验证临时栈并重跑完整流程通过。最后一次包含流水拒写、后台补发、会话切换和 320 像素订单展开。故障注入和合成账号仅用于本次新建的临时数据库。没有连接生产数据、发出真实邮件或部署。上述订单保护适用于带原号重试的新购买，不追补旧版丢失的写入。浏览器暂存依赖当前登录和标签页，跨端查询以服务端已受理记录为准。
