## 1. 实现与验证

- [x] 1.1 先写分类回归，再实现低度违规分类、独立开关、置信度与严重违规隔离。验证限额、超时与私有预览。
- [x] 1.2 在 MongoDB 和真实写入口验证公开版本、私下投递、并发与失败重试，覆盖帖子、回复、编辑、草稿发布和公开质询。
- [x] 1.3 实现通知中心查询、本人反馈和申请复核，验证已读、越权、重复提交、原文变化和隐藏。
- [x] 1.4 实现按板块复核、维持与撤销及审计、结果通知。验证越权、并发冲突、旧版本保护和投递恢复。
- [x] 1.5 实现作者端交流提醒交互，验证反馈、复核、结果通知、错误和会话切换。
- [x] 1.6 实现治理台提醒队列、筛选、处置与审计展示，验证空态、翻页、并发、失败和账号隔离。
- [x] 1.7 在隔离环境使用受控分类响应、真实服务与浏览器验收两个账号和移动端操作。
- [x] 1.8 核对永久删除与待复核记录，完成 change-review 和设计核对，执行全量回归、构建及工作流检查，更新账本和验证证据。

## 交付评审修正（2026-12-29）

- [x] 核对提醒补投与删除、撤销与列表切换交错后的最终状态。

已运行 `DiscussionReminderDeliveryTests`、`DiscussionReminderRetentionTests`、`ModerationRemindersView.test.ts`。在实际写入前暂停补发，分别执行作者永久删除和过期清理，并验证撤销时的筛选切换。

复审用 `Erasure_cannot_delete_a_review_accepted_during_notification_cleanup` 在批量删除开始时补入提醒并由作者发起复核。清理后原复核编号和受理时间均在，帖子关联已移除。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 提交 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 和验证证据。
- [x] 2.3 核对 CI 与评审结果。
- [x] 2.4 合并至 master。
- [x] 2.5 合并后归档、同步现行规范与模块账本，核对 pm-plan 和 Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

2026-12-29，Asia/Shanghai。以用户确认的“私下提醒作者，可反馈或申请复核，运营者可撤销，不计账号处罚”为验收口径，核对了五份增量规格及论坛和前端模块设计。

| 核对项 | 结果与回归入口 |
| --- | --- |
| [分类与严重违规隔离](./specs/forum-ai-moderator/spec.md) | 沿用一次调用及每日额度。两项开关同时开启才判定轻微类别，默认阈值 0.90。无效结果、超时和私有预览不发提醒。同作者查重单独生效，只向原复审队列发送重复命中。[分类测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/DiscussionReminderGateTests.cs) |
| [公开版本和私下投递](./specs/forum-discussion-reminders/spec.md) | 帖子、回复、公开编辑、草稿发布和公开质询按成功落库版本投递。更改标签或提交相同文字不发新提醒，未发布内容和失败的旧版本不误发。确认投递后正文所在集合仅保留关联编号和投递状态。[写入测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/DiscussionReminderWriteTests.cs)及[补发测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/DiscussionReminderDeliveryTests.cs) |
| [作者通知与反应](./specs/in-app-notifications/spec.md) | 按收件人读取，已读不算反馈。相同选择重试不改动首次时间，已有反馈可以再申请复核。原文变更后停止跳转。结果通知保留历史动作，同时核对当前状态。无模型原文、置信度及处置人身份。[作者测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/DiscussionReminderAuthorTests.cs)及[通知界面](../../../../frontend/src/views/NotificationsView.test.ts) |
| [运营者处置与审计](./specs/forum-moderation-audit-feed/spec.md) | 授权范围先于计数和分页，避免同名板块扩大授权。处置核对当前状态，维持还需原文版本匹配。人工操作记录操作者、时间和单独的投递编号，失败重试不会重复写入或阻止撤销。关闭新提醒后保留既有操作。[运营端测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/DiscussionReminderModerationTests.cs)及[工作台测试](../../../../frontend/src/views/ModerationRemindersView.test.ts) |
| [永久删除和到期清理](./specs/forum-soft-delete/spec.md) | 普通通知随原文清除，独立的私下复核记录移除帖子及回复编号，结果只引用原始提醒。保留不含正文的处理记录，原文不可见时仍可撤销。已写入审计的原有保留规则不变。[清理测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/DiscussionReminderRetentionTests.cs) |

### 失败复现和修正

- 最初 6 项分类用例中有 5 项失败。并发测试另复现当日已用 5、上限 6 时，25 个请求把计数增加到 30。现按 UTC 日期原子领取额度。另用忽略取消的慢分类器复现超时后仍发提醒，改为由门禁执行截止时间。
- 初始 8 项写入用例有 6 项失败。除缺少通知外，草稿在审核中被修改后仍按旧版本发布。现核对原作者、状态、版本及原文，失败返回 `CONTENT_CHANGED`，胜出的版本才入队。用 MongoDB 校验器分别拒绝提醒、投递确认、审计和结果写入，验证恢复后保留已读及反馈。
- 作者接口初测 8 项失败，治理接口初测 10 项失败。实现后又复现被删除帖子的待办丢失、重复文字绕过查重、旧版提醒仍带有分类细节，分别补测并修复。用例覆盖两个操作者同时维持与撤销、一条回复对应两名不同收件人、撤销后补发和跨页查看。
- 通知页面新增的 5 项用例初测均失败。挂载真实表单并保留按钮原生类型后验证可提交及取消。治理页另复现同账号更换板块授权时旧记录残留，现按会话、角色和板块范围隔离，刷新为相同授权不会重复请求。

## 验证记录

本轮于 2026-12-29 进行，以下均为当前组合工作区的本地结果。任务级验证中切换过滤条件的用例有重叠，不与完整套件重复相加。

| 验证范围 | 命令与实测 |
| --- | --- |
| 定向回归 | `dotnet test backend/tests/JIssWeb.Model.Api.Tests --filter "FullyQualifiedName~DiscussionReminder"` 通过 56 项。前端在 `frontend` 执行 `npm test -- src/views/ModerationRemindersView.test.ts src/constants/moderationAuditActions.test.ts src/views/moderationReviewQueue.test.ts src/views/NotificationsView.test.ts src/api/discussionReminders.test.ts` 通过 74 项。 |
| Vue 和生产构建 | `npx vue-tsc --noEmit` 分别指定 `-p tsconfig.app.json` 和 `-p tsconfig.json` 均通过。`npm test -- --maxWorkers=4` 通过 53 个文件共 592 项。使用本地测试端口执行 `npm run build -- --manifest` 与 `node ../scripts/workflow/measure-home.mjs dist`，首页 JS 和 CSS 共 32 个资源，gzip 合计 303,325 字节。 |
| 服务构建 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo` 成功，0 警告、0 错误。`dotnet publish backend/src/JIssWeb.Model.Api/JIssWeb.Model.Api.csproj --no-restore -c Release -m:2 -o <临时目录>` 成功。源码配置、示例和发布产物的总开关及提醒开关均关闭，阈值为 0.90。 |
| 规范与工作流 | `openspec validate add-moderation-warnings --strict` 和 `openspec validate --all --strict` 通过，全部 81 项成功。`npm run workflow:check` 通过，7 个模块、9 个进行中变更。`npm run workflow:test` 通过 11 项。用 `node --test` 执行后端入口、测试镜像、本地隔离栈和里程碑同步的 4 组测试，24 项通过，均未跳过。 |
| 后端五个项目 | Git Bash 执行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh`，使用本地 Docker Redis，含十万帖基准。Model 1,025、User 92、Report 57、Accounting 72、Frontend.Bff 34，合计 1,280 项通过，0 失败、0 跳过。 |
| 浏览器 | `npm test --prefix scripts/e2e` 在三套隔离环境通过 58 个检查点。[交流提醒流程](../../../../scripts/e2e/reminders.mjs)核对两类判定、320 像素触屏反馈与键盘申请、390 像素维持与撤销、旧标签页冲突、回复定位及原文变更后的拒绝维持。首轮两条提醒对应三条结果通知和三条人工审计，账号处罚、积分流水与隐藏队列均为零。 |
| 文件 | `git diff --check` 与 `git diff --cached --check` 通过。另核对本轮文件和未跟踪文本，未发现多余行尾空白、末行缺少换行或编码替代字符。 |

本地验证使用合成账号、临时 MongoDB 和 Redis、真实服务与 Chromium。分类由本机回环地址返回受控响应，未评估线上模型准确度、外部服务可用性或生产负载。两项开关均默认关闭。未提交、创建 PR、触发远端 CI 或部署，交付和归档项待办理。
