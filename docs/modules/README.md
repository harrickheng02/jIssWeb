# 模块地图与进度入口

> **怎么读**：先读本页定位模块 → 读该模块的 `design.md` 与 `ledger.md` → 再读相关的现行 `openspec/specs/`。有 active change 时再读其 `openspec/changes/<change>/`。
> **流程权威**：[docs/development/WORKFLOW.md](../development/WORKFLOW.md)。账本只记有证据的事实；本页只是导航与快照，详情以账本和 git/PR 为准。
> **最近盘点** 2026-12-29（Asia/Shanghai）。本轮交付依据为 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 的合并提交 `cf121b9`。实时变更见 `openspec list`。

| 模块 | 主责边界 | 设计规格 | 实现账本 | 账本当前阶段 |
| --- | --- | --- | --- | --- |
| `identity` | User.Api：JWT 签发、注册/验证/登录、密码重置、资料、注册护栏 | [design.md](./identity/design.md) | [ledger.md](./identity/ledger.md) | 注册护栏与版主板块范围已归档 |
| `forum` | Model.Api 论坛域：内容、互动、举报、治理、反垃圾、AI 版主 | [design.md](./forum/design.md) | [ledger.md](./forum/ledger.md) | 质询计时、个人内容与通知中心、举报进度、私下提醒及复核已归档。治理事项 #18 继续开放。 |
| `turing-arena` | Model.Api 图灵场域：智能体、指认/揭露、积分、奖章、轮换、经验继承 | [design.md](./turing-arena/design.md) | [ledger.md](./turing-arena/ledger.md) | 质询调度、周揭露恢复、外部接管和周报已经交付。已结算战绩仅本人可查。 |
| `reporting` | Report.Api：只读投影、运营仪表盘、图灵名人堂、注册面板 | [design.md](./reporting/design.md) | [ledger.md](./reporting/ledger.md) | 周报、本人战绩、研究导出和名人堂隐私边界已归档。运营游戏进展仅提供汇总。 |
| `frontend` | Vue 3 SPA：路由、数据访问、视图、样式令牌、BFF 消费 | [design.md](./frontend/design.md) | [ledger.md](./frontend/ledger.md) | 个人中心、技能、赛季、治理、接入授权和周报已归档。角色或管辖板块改变会使旧详情与证据响应失效。 |
| `accounting` | Accounting.Api 积分结算、技能购买与库存 | [design.md](./accounting/design.md) | [ledger.md](./accounting/ledger.md) | Accounting.Api 的旧周核验、技能订单、季度归档和迟到补记已随本批交付。 |
| `platform` | 共享层、Gateway/BFF、Docker、CI、OpenSpec/pm-plan 与开发流程 | [design.md](./platform/design.md) | [ledger.md](./platform/ledger.md) | 本批账本登记规则和隔离回归已归档。当前维护七个模块。 |

## V1.0 交付

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批 11 项变更已归档。63 条需求和 213 个场景逐项核对，未发现遗漏。

功能保持冻结。发布包仅在隔离环境完成试运行。生产切换、公开发布及推广尚未执行。发布顺序、验收和回退见[交付清单](../development/V1-RELEASE.md)。

## 2026-12-29 交接记录

- PR #64、#65 分别隔离论坛测试依赖、优化热榜查询索引，沿用原有接口契约。PR #66–#79 的 14 个变更已按合并顺序归档。各模块的交付表链接到现行规范、合并提交和原始验证记录。
- GitHub 显示 #64–#68 各通过 3 项检查，#69–#79 各通过 4 项检查。#69 起加入[浏览器回归](../../scripts/e2e/README.md)。这些是原 PR 的结果。归档核对时未重新运行产品套件，#66、#67 未查到独立评审通过记录。
- [图灵场周报](../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md)按上海自然周展示已揭露 AI 及仍公开的自白帖。只有本人能查到自己的命中和误判。名人堂隐藏揭露者，运营后台的游戏进展只显示汇总。首页公告、往期翻页、登录回跳和自白详情已接通。参见[阅读周报](../arena-weekly.md)。
- [外部 Agent 与研究下载](../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md)支持管理员为指定 Agent 开通、轮换和撤销发帖回复凭证，按申请编号授权研究者下载已公开结算周的聚合数据。参见[接入示例](../external-agent.md)和[数据字典](../research-data.md)。
- [交流提醒](../../openspec/changes/archive/2026-12-29-add-moderation-warnings/tasks.md)已接通作者私下提醒、反馈、申请复核、按板块维持与撤销。默认关闭新判定，不计账号处罚，不影响公开内容或积分。
- [侦探赛季](../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md)已归档。季末归档实际指认收支，新季度从零计分，保留可消费余额和原月度衰减。周揭露中断后可按原期补记。
- [我的举报](../../openspec/changes/archive/2026-12-29-track-my-forum-reports/tasks.md)覆盖帖子与回复的举报回执、进度查询、通知跳转和处理冲突保护。
- [个人中心内容](../../openspec/changes/archive/2026-12-29-improve-personal-forum-lists/tasks.md)覆盖本人帖子与回复的状态筛选、楼层定位、收藏顺序、公开互动与并发核对。
- [通知中心](../../openspec/changes/archive/2026-12-29-organize-notification-center/tasks.md)覆盖分类未读数、按需已读、复审通过后投递和失效链接处理。
- [收到的质询](../../openspec/changes/archive/2026-12-29-add-inquiry-inbox/tasks.md)覆盖本人收件、通知独立已读、首次公开后的完整回应期、待审回复与有效任务调度。已归档。
- [侦探技能订单](../../openspec/changes/archive/2026-12-29-recover-detective-orders/tasks.md)覆盖本人购买记录、原单核对、同号去重与中断补发。
- [侦探技能业务回归](../../openspec/changes/archive/2026-12-29-complete-detective-skills/tasks.md)覆盖结算、购买、核销、匿名标记、质询回应及通知。交付证据见上方 PR。
- [账本登记检查](../../openspec/changes/archive/2026-12-29-check-active-ledger-entries/tasks.md)只认可进行中章节的完整变更名称。
- [治理长期事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18) 继续开放。已补录举报队列、版主权限、复核、编辑、未揭露内容隔离及交流提醒。

## 2026-12-27 进度快照

- **V0.3「可运营」已收尾**：运营仪表盘（#36）、账号轮换器（#54）、AI 版主阶段一（#55）此前已交付；侦探技能商店随 #35 交付；小范围开放注册 PR #56 经复核修复（`be31233`）后于 2026-12-20 合并（`588a725`），归档为 `2026-12-20-registration-rollout-gate`，现行契约 `openspec/specs/registration-gate/spec.md`。`pm-plan.yaml` 的 V0.3 描述已同步为全部交付。
- **流程重构已交付**：文档驱动、账本追踪、测试护栏流程经 PR #57 合并（`dab00d8`），CI run `50609425200` 的 Backend、Frontend、Workflow docs 三项全绿；归档为 `2026-12-20-docs-driven-development-workflow`，现行契约 `openspec/specs/development-workflow/spec.md`。六模块 design/ledger 双文件、OpenSpec/提示词/规则/PR 模板、零依赖校验器与 CI 文档 job 均已生效。
- **M3 #24「反机器人分布式风控增强」已收尾**：全部子项 #25/#26/#27/#28/#29 closed，父 #24 已关闭；`pm-plan.yaml` 与 GitHub 里程碑描述已同步。change-D / Issue #28 行为信号降速经 PR #58 合并 `fc21252`、CI run `50618796795` 三项全绿，归档 `2026-12-20-forum-anti-spam-behavior-signals`，现行 `forum-behavior-signals`（17 条新增行为信号测试 + 3 条前端错误映射测试；安全复核后默认不信任 XFF、显式可信时只取网关追加最右端）。change-E / Issue #29 屏蔽词运营化经 PR #59 合并 `4316cd5`、CI run `50620627078` 三项全绿，归档 `2026-12-20-forum-blocked-words-operational`，现行 `forum-blocked-words-registry`（10 条新增集成测试 + 6 条前端 API/错误映射测试；权限为 admin 或 scope 覆盖全部板块的全局 moderator，静态词以 marker + `$setOnInsert` 一次性迁移）。
- **Report 响应兼容已归档**：PR #60 修复四个只读接口的客户端解包。见 [现行规范](../../openspec/specs/report-raw-response-client/spec.md)和[验证记录](../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)。真实 Chrome 的 32 项断言涵盖注册、仪表盘和屏蔽词管理，真实 Redis 的重复发帖拦截已单独验证。
- **M3 排序、报表与审计**：#6 的排序回退和管理员区间查询、#9 的可配置趋势热榜、#18 的审计筛选修复已随 PR #62 交付。#18 保持长期跟踪。草稿、搜索、软删除规范已补全概述。
- **验证边界**：PR #62 本地 Model 筛选 313、User 48、Report 55、前端 Vitest 120、工作流 7 项全部通过，规范严格校验 72/72。桌面和窄屏首页、管理员面板使用隔离业务数据和测试会话，审计两页使用受控响应。未执行所有历史环境性用例及生产规模压测。

## 维护约定

1. 新模块：复制 [`module-design.md`](../development/templates/module-design.md) 与 [`module-ledger.md`](../development/templates/module-ledger.md)，创建 `docs/modules/<module>/design.md`、`ledger.md`，并在上表登记。
2. 施工中：每个 active change 必须至少登记在一个模块账本的「进行中」；`npm run workflow:check` 检查双文件、必需章节、相对链接和 active change 覆盖率。
3. 合并后才算已交付：归档同步现行 spec 后，更新模块账本与快照；不要把 PR 已开写成已交付。
