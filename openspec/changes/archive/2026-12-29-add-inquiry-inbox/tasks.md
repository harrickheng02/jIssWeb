## 1. 实现与验收

- [x] 1.1 编写 HTTP 和调度回归，验证审核后完整回应期、重复审核、待审回复及迟到回复。
- [x] 1.2 修正首次公开计时、按时提交判定和旧帖调度，验证原通知和调度约束。
- [x] 1.3 测试并实现本人质询分类、可见范围、个人待审提示与稳定游标分页。
- [x] 1.4 接通个人中心、通知入口、筛选与直达回复，覆盖跨身份、失败重试和到期变化。
- [x] 1.5 用双账号真实浏览器流程复测通知、私有列表、公开回复、状态迁移与窄屏表现。
- [x] 1.6 完成 change-review，复核并反向更新设计及 delta，执行完整回归、构建、规范和工作流校验，记录证据并更新各模块账本。

## 交付评审修正（2026-12-29）

- [x] 验证审核补激活与通知轮询交错时有效回复不丢失。

已运行 `ArenaSkillHttpTests`。用待核对和已由旧版投递两种持久状态模拟交错，验证首发截止时间不变、有效回复计入且没有多余提醒。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 提交 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 和验证证据。
- [x] 2.3 核对 CI 与评审。
- [x] 2.4 合并到 master。
- [x] 2.5 合并后归档、更新现行规范与模块账本，核对 pm-plan 和 Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

- 对照[技能商店](../../../specs/arena-skill-shop/spec.md)、[站内通知](../../../specs/in-app-notifications/spec.md)及[原有技能增量](../2026-12-29-complete-detective-skills/specs/arena-skill-shop/spec.md)核对资格、内容治理与调度约束。[本次设计](./design.md)沿用用户身份、既有发帖流程、通知去重和每日额度，未引入新的扣费或奖惩。
- [图灵场](../../../../docs/modules/turing-arena/design.md)在收件人范围内按截止时间和任务主键排序，过滤不可见原帖后再截取一页，按页查询本人最早的待审回复。只用公开帖子编号翻页。普通成员、版主和管理员的读取权限相同。新接口不变更已读时间、浏览量或回应任务。
- [论坛](../../../../docs/modules/forum/design.md)把首次公开时间和原帖的状态一起保存。复查发现保存审核决定后、真正公开前发生中断会损失整段回应期。现按实际公开时刻判定，恢复时也能补认期间已发表的回复。旧任务不延长，直接公开也从自动判定结束后计时。
- [前端](../../../../docs/modules/frontend/design.md)在通知与质询间保留未读状态。原帖重新核对截止时间、身份、锁定与本人待审情况，符合条件才聚焦。到期后仍提示按时提交的待审回复。普通网络错误可原页重试，失效游标只从当前分类首页自动恢复一次。上述约束已写入[技能增量](./specs/arena-skill-shop/spec.md)和[通知增量](./specs/in-app-notifications/spec.md)。

## 验证证据（2026-12-29，本机 Windows）

| 范围 | 命令或用例 | 实际结果 |
| --- | --- | --- |
| 先复现再修复 | [质询与审批](../../../../backend/tests/JIssWeb.Model.Api.Tests/ArenaSkillHttpTests.cs)、[有效任务调度](../../../../backend/tests/JIssWeb.Model.Api.Tests/AgentInquiryTests.cs) | 复现审核排队耗尽期限、到期回复误记和旧帖退出候选。覆盖自动判定、重复审核、审批中断、截止前 1 毫秒、截止时刻及之后 1 毫秒，90 天前的有效质询仍消耗原额度 |
| 本人只读查询 | [MongoDB HTTP 集成测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/MyInquiryInboxTests.cs) | 起初接口不存在，补齐后验证未登录拒绝、跨账号、五种不可见帖、同一截止时间的翻页、原帖下架、待审、历史与禁止缓存。与审核、调度等关联用例共 173 项通过 |
| 页面与客户端 | [列表](../../../../frontend/src/views/me/MeInquiriesView.test.ts)、[接口](../../../../frontend/src/api/inquiryInbox.test.ts)、[原帖](../../../../frontend/src/views/postDetailNavigation.test.ts)、[通知离页](../../../../frontend/src/views/sessionLogout.test.ts) | 4 个文件共 79 项通过，覆盖失效游标恢复、普通网络错误重试、会话切换、设备时间偏差、截止后待审提示和资格变化 |
| 后端构建 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo` 和 Model.Api 的 `dotnet publish --no-restore -c Release` 到临时目录 | 解决方案 0 警告、0 错误，Release 发布构建成功 |
| 后端全量 | Git Bash 运行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh` | Model 821、User 92、Report 57、Accounting 62、BFF 34，共 1,066 项通过，0 跳过，含真实 Redis 和十万帖基准 |
| 前端全量 | 在 frontend 运行 `npm test -- --maxWorkers=4`、`npx vue-tsc --noEmit -p tsconfig.json` 和 `npx vue-tsc --noEmit -p tsconfig.app.json` | 44 个文件共 443 项通过，0 跳过，两套类型检查均通过 |
| 前端生产构建 | 在 frontend 运行 `npm run build -- --manifest` 和 `node ../scripts/workflow/measure-home.mjs dist` | 首页 25 个 JS 和 5 个 CSS 资源共计 gzip 301,302 字节 |
| 双账号 Chromium | `npm test --prefix scripts/e2e`，[技能与回应](../../../../scripts/e2e/skills.mjs)和[分页与到期](../../../../scripts/e2e/inquiries.mjs) | 双账号从发起、未读通知、个人入口到公开回应并重载历史均通过。320 像素下验证管理员隔离、锁定、回复待审和 12 条记录中隐藏第 10 条后重新定位、继续加载及到期提示 |
| 工作流 | `openspec validate add-inquiry-inbox --strict`、`openspec validate --all --strict`、`npm run workflow:check`、`npm run workflow:test` 及后端运行器、镜像、隔离栈、里程碑脚本测试 | 严格校验 76 项通过。7 个模块、4 个进行中变更通过账本校验。流程与脚本测试分别 11 项和 24 项通过 |

## 覆盖边界

浏览器使用本机隔离服务、临时 MongoDB 和 Redis 以及两个合成账号。长时间等待、审核中断以本地数据库状态复现。调度使用测试模型，未调用外部模型。回退兼容和多集合写入的短暂间隔见[设计](./design.md)。本记录只证明本地实现和验证，不代表已提交、通过远程 CI 或合并。

2026-12-29 在[图灵场周报回归](../2026-12-29-publish-arena-weekly-recaps/tasks.md)中，整 30 分钟的首屏断言偶发读到 29 分钟。已固定[该测试](../../../../frontend/src/views/me/MeInquiriesView.test.ts)内两次取值的本地时钟，保留服务端校时、向下取整与到期规则。单文件 9 项通过，随后两轮前端全量分别为 691 项和 706 项，均通过。
