## 1. 实现与验证

- [x] 1.1 先用 HTTP 和 MongoDB 测试复现本人查询、范围隔离及进度回执缺口。
- [x] 1.2 实现本人列表与详情，验证状态、分页、标题与历史数据的可见范围。
- [x] 1.3 实现重复回执、通知入口与交错处理保护，核对首个受理时间和失败恢复。
- [x] 1.4 完成个人中心进度页与查询，验证筛选、翻页、详情、失败及会话切换。
- [x] 1.5 打通提交、重复举报、通知与原帖入口，避免虚假回执和跨身份误操作。
- [x] 1.6 以隔离双账号验收真实提交、治理、回看、身份隔离和窄屏操作。
- [x] 1.7 验证治理队列的旧页面不能覆盖新进度，冲突后刷新同一筛选，不自动重发。
- [x] 1.8 针对帖子与回复编号重合的历史记录，统一查询与通知范围，限制关联数据读取。
- [x] 1.9 进行 change-review，按发现的问题同步修订设计和增量，完成全量回归、构建和账本，记录命令与结果。

## 交付评审修正（2026-12-29）

- [x] 验证换号、卸载、缩权时证据包和预览隔离，核对旧工单回执。

已运行 `MyReportProgressTests` 和 `useModerationReportsQueue.test.ts`。覆盖换号、缩权、离页、相同授权重新排序，以及缺失父帖编号的主帖和回复工单。

复审用 `postDetailNavigation.test.ts` 覆盖角色或板块变化时已显示的待审帖、迟到的帖子和回复，以及同一授权调整顺序后保留输入。详情、退出、提醒和举报队列合计 130 项通过。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 提交 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 及验证证据。
- [x] 2.3 核对 CI 和评审结果。
- [x] 2.4 合并至 master。
- [x] 2.5 合并后归档、同步现行规范与账本，核对 pm-plan 和 Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

- 在核对 [forum-report-api](./specs/forum-report-api/spec.md) 与现行 [举报接口](../../../specs/forum-report-api/spec.md) 时，确认个人入口只按会话中的举报人查询，治理角色不扩大个人范围。用同号帖子和回复复现两项公开记录被误排除的问题。按目标类型核对记录中的父帖和实际父帖后，个人列表、详情、通知与治理队列只排除未揭露的两条。普通内容隐藏时保留本人进度与说明。
- 用两条独立数据库连接模拟校验与写入之间的交错操作，验证受理、结案和重开。队列带回所见的更新时间，过期操作只触发重新查询。正常修改和主动重开仍可用。首次受理时间和操作人保持不变。重开遇到新的进行中举报时两条都保留。
- 按 [提交与治理](./specs/forum-report-moderation-ui/spec.md) 和 [站内通知](./specs/in-app-notifications/spec.md) 核对个人信息的返回范围。重复举报只回传原编号，不覆盖输入或原说明。服务端已保存但回包丢失时，新标签可核对本人记录，原标签不重发。通知投递失败不影响已保存的状态。过期提醒不再带个人进度入口。
- 依照 [个人中心增量](./specs/forum-personal-center/spec.md) 验证筛选和页码可恢复，记录状态变更后详情以当前结果为准。过期、越权与未揭露记录统一不可用。旧请求和切换账号均不会在当前页留下原说明。只有可公开且位置匹配的原帖、回复可以跳转。
- 首次实现会在聚合完成后再读回复和帖子。把公开位置和标题合并到同一次聚合后，通过驱动的命令记录核对列表、详情各一次读取。查询从举报人索引出发，不再先取全站未揭露记录。治理队列兼容无更新时间的历史文档。校验期间发现的变量重名和可空类型告警均已修复。

## 验证证据（2026-12-29，本机 Windows）

| 范围 | 命令或回归落点 | 结果 |
| --- | --- | --- |
| 举报接口、隐私与并发 | [MyReportProgressTests.cs](../../../../backend/tests/JIssWeb.Model.Api.Tests/MyReportProgressTests.cs)，`dotnet test backend/tests/JIssWeb.Model.Api.Tests --filter FullyQualifiedName~MyReportProgressTests` | 原实现首批 32 项失败。补齐个人查询、通知关联和交错处理后，新增用例共 53 项通过，0 跳过。包括临时库写入拒绝、两个数据库连接、旧页面版本、同号目标和单次读取 |
| 后端关联回归 | 同项目按 `FullyQualifiedName~` 分别匹配 `MyReportProgressTests`、`ForumReportTests`、`ForumReportNotificationTests`、`ForumReportEvidenceTests`、`ForumReportRetentionPurgerTests`、`ForumReportTargetVisibilityTests`、`SharedBoardReportTests`、`ArenaPrivateReportContextTests`、`NotificationCategoryTests`、`ArenaPrivateHistoryTests`、`ArenaPrivateForumAccessTests`、`ForumReportModerationAuditTests`，条件以逻辑或连接 | 198 项通过，0 跳过 |
| 客户端与页面 | 在 frontend 运行 `npm test -- src/api/myReports.test.ts src/views/me/MeReportsView.test.ts src/views/postDetailNavigation.test.ts src/views/NotificationsView.test.ts src/composables/useModerationReportsQueue.test.ts` | 5 个文件共 173 项通过，覆盖回执、进度、筛选、楼层定位、单条已读、会话切换和旧治理操作 |
| 构建与发布包 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo`，Model.Api 执行 `dotnet publish --no-restore -c Release` 到临时目录 | 构建和本地发布包成功，0 警告、0 错误 |
| 前端全量 | 在 frontend 运行 `npm test -- --maxWorkers=4`、`npx vue-tsc --noEmit -p tsconfig.app.json` 和 `npx vue-tsc --noEmit -p tsconfig.json` | 50 个文件共 565 项通过，两次类型检查通过 |
| 前端生产构建 | 在 frontend 运行 `npm run build -- --manifest` 和 `node ../scripts/workflow/measure-home.mjs dist` | 构建通过，首页 27 个 JS 和 5 个 CSS，gzip 共 302,901 字节 |
| 后端全量 | Git Bash 执行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh` | Model 939、User 92、Report 57、Accounting 62、BFF 34，共 1,184 项通过，0 失败，0 跳过 |
| 双账号 Chromium | `npm test --prefix scripts/e2e`，见 [举报回归](../../../../scripts/e2e/reports.mjs) | 45 个检查点通过。核对 320 像素下的回执、通知、500 字说明、楼层跳转、分页和历史状态，管理员个人范围、双标签过期操作与断线核对均通过 |
| 规格和项目门禁 | `openspec validate track-my-forum-reports --strict`、`openspec validate --all --strict`、`npm run workflow:check`、`npm run workflow:test` | 79 项规格和变更通过。7 个模块和 7 个进行中变更已登记，工作流测试 11 项通过 |
| 其他校验 | `node --test scripts/workflow/test-backend.test.mjs scripts/workflow/pull-test-images.test.mjs scripts/e2e/stack.test.mjs scripts/github-sync/milestones.test.mjs`、`git diff --check`、`git diff --cached --check` 和新增文件空白检查 | 24 项脚本测试通过，无空白错误 |

## 覆盖边界

仅在本机隔离环境使用合成账号、临时 MongoDB 和 Redis。部分历史状态与审核结果由临时库夹具模拟，窄屏使用 Chromium 的视口验证。未连接生产数据、外部邮件或外部模型。没有实机浏览器、生产规模压测或主机故障演练。

通知、治理审计与举报状态为跨集合写入，进度可能先于通知可见。投递失败可由同一操作重试，未增加后台补发任务。保留期限届满且记录被清理后无法从通知恢复。旧版调用方省略更新时间时，服务端仍保护请求内的交错写入，无法识别发起请求前该页面是否已过时。本轮未提交、推送、创建 PR、合并或部署。
