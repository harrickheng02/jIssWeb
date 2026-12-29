## 1. 实现与验证

- [x] 1.1 先通过 HTTP 及 MongoDB 测试复现通知分类、计数、已读范围和复审投递缺口。
- [x] 1.2 完成后端分类与批量操作，验证权限、未发布批次、分页、空值与重复参数及幂等。
- [x] 1.3 补齐待审回复获准后的通知，验证重试、重复来源、自回复、隐藏内容与首读时间。
- [x] 1.4 测试并实现通知页、路由筛选、未读页回退、单条和分类操作、快速返回、手动刷新与轮询顺序及跨会话隔离。
- [x] 1.5 验证并修复已移除回复和非公开原帖的失效链接，确认返回标签页后同步已读及可见性。
- [x] 1.6 在隔离双账号浏览器校验分类、未读数、点击原帖与回复定位、回执晚到、奖励放行、窄屏和跨身份行为。
- [x] 1.7 完成 change-review，核对设计与增量，执行全量回归、构建和流程校验，记录命令与证据，更新模块账本。

## 交付评审修正（2026-12-29）

- [x] 校验历史举报通知快照，保留进度和已读状态。

已运行 `MyReportProgressTests`、`ForumReportNotificationTests` 和 `NotificationCategoryTests`。验证待审、删除和改名后重新公开，保留按分类读取和单条已读。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 提交 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 及验证证据。
- [x] 2.3 核对 CI 和评审结果。
- [x] 2.4 合并至 master。
- [x] 2.5 合并后归档、更新现行规范与账本，核对 pm-plan 和 Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

- 按[站内通知](../../../specs/in-app-notifications/spec.md)和[深层链接与幂等](../../../specs/m2-in-app-notifications-minimal/spec.md)复核[已读与投递增量](./specs/in-app-notifications/spec.md)及[分类与链接增量](./specs/m2-in-app-notifications-minimal/spec.md)。普通离开不再触发全部已读，质询是否回应与通知已读互相独立。只在当前收件人和已放行记录中处理，不允许客户端指定账号。
- [论坛接口](../../../../backend/src/JIssWeb.Model.Api/Controllers/ForumNotificationsController.cs)按分类过滤后再分页。未读统计、单条、按类、全部操作使用相同的可见范围。分类操作有独立路由，服务端不认识分类时不扩大操作范围。当前页只批量核验公开帖子与回复的对应关系，原通知摘要、审计和已读时间保持不变。
- [复审服务](../../../../backend/src/JIssWeb.Model.Api/Services/ForumReviewDecisionService.cs)根据实际回复与父帖投递。复用审核决定、评论数回执和回复编号唯一索引，只在真正公开的路径提醒一次。[论坛设计](../../../../docs/modules/forum/design.md)与[本次设计](./design.md)记录了恢复条件和历史数据边界。
- [通知页](../../../../frontend/src/views/NotificationsView.vue)按用户实际操作选择已读范围。复查发现 Ctrl 点击、中键打开和快速返回可能错过更新，手动刷新后页头也可能保留旧数值。现由当前会话处理回执，[用户摘要](../../../../frontend/src/composables/useCurrentUser.ts)按成功请求的发起顺序接收未读数，防止迟到结果覆盖。无效分类不加载全部消息，不显示批量按钮。[前端设计](../../../../docs/modules/frontend/design.md)已同步。

## 验证证据（2026-12-29，本机 Windows）

| 范围 | 命令或用例 | 实际结果 |
| --- | --- | --- |
| 后端复现与回归 | [分类与可见性](../../../../backend/tests/JIssWeb.Model.Api.Tests/NotificationCategoryTests.cs)、[审批与中断恢复](../../../../backend/tests/JIssWeb.Model.Api.Tests/ReviewedReplyNotificationTests.cs) | 先复现分类计数与操作缺失、复审通过未投递和失效回复仍可定位。新增 27 项，包括空值与重复分类、临时拒绝通知写入、恢复审批、重复审核、自回复、跨账号和未放行批次。与通知、审核、质询、揭露、举报和内容编辑等关联用例共 237 项通过 |
| 页面与客户端 | 在 frontend 运行 `npm test -- src/views/NotificationsView.test.ts src/views/sessionLogout.test.ts src/api/notificationCategories.test.ts src/composables/useNotificationBadge.test.ts src/composables/useCurrentUser.test.ts` | 5 个文件共 36 项通过。复现并修复回执晚到、保留原标签和手动刷新时页头计数过期。验证无效地址、旧服务缺少分类计数、会话切换、同账号续期、重复点击、筛选、分页、失败重试和旧响应乱序 |
| 后端构建 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo`，Model.Api 执行 `dotnet publish --no-restore -c Release` 到临时目录 | 解决方案 0 警告、0 错误，Release 发布构建通过 |
| 后端全量 | Git Bash 执行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh` | Model 848、User 92、Report 57、Accounting 62、BFF 34，共 1,093 项通过，0 跳过，含 Redis 集成与十万帖基准 |
| 前端全量 | 在 frontend 运行 `npm test -- --maxWorkers=4` 及 `npx vue-tsc --noEmit -p tsconfig.json`、`npx vue-tsc --noEmit -p tsconfig.app.json` | 46 个文件共 468 项通过，0 跳过，两套类型检查通过 |
| 生产构建 | 在 frontend 运行 `npm run build -- --manifest` 和 `node ../scripts/workflow/measure-home.mjs dist` | 首页 26 个 JS 和 5 个 CSS 共计 gzip 301,523 字节 |
| 双账号 Chromium | `npm test --prefix scripts/e2e`，[复审场景](../../../../scripts/e2e/review.mjs)和[通知中心](../../../../scripts/e2e/notifications.mjs) | 首次发现空格键切换后开关的原生选中状态与无障碍属性不一致，修正后键盘和触屏均通过。验证审核单次投递、回复高亮、后退后放行延迟请求、失效楼层回看原帖、320 像素下无效分类恢复、跨页筛选与已读范围，以及先全部已读再放行奖励后手动刷新 |
| 工作流 | `openspec validate organize-notification-center --strict`、`openspec validate --all --strict`、`npm run workflow:check`、`npm run workflow:test` 及后端运行器、镜像、隔离栈和里程碑脚本测试 | 严格校验 77 项通过。7 个模块、5 个进行中变更通过账本校验。流程与脚本测试分别 11 项和 24 项通过 |

## 覆盖边界

浏览器仅使用本机隔离的七个服务、临时 MongoDB 与 Redis 及两个合成账号。用临时数据模拟待审和奖励放行，未连接生产库、真实用户、外部邮件或模型。未批量补发历史审批提醒，未做生产并发压测。单机多集合写入存在短暂间隔，见[恢复与回退](./design.md#risks-and-rollback)。当前记录只覆盖本地实现和验收，尚未提交、推送、创建 PR 或部署。
