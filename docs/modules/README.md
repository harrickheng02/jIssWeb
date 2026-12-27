# 模块地图与进度入口

> **怎么读**：先读本页定位模块 → 读该模块的 `design.md` 与 `ledger.md` → 再读相关的现行 `openspec/specs/`。有 active change 时再读其 `openspec/changes/<change>/`。
> **流程权威**：[docs/development/WORKFLOW.md](../development/WORKFLOW.md)。账本只记有证据的事实；本页只是导航与快照，详情以账本和 git/PR 为准。
> **最近盘点**：2026-12-27（Asia/Shanghai）。已合并基线：PR #56 `588a725`（注册护栏）、PR #57 `dab00d8`（流程重构）、收尾归档 `5fd28f6`、PR #58 `fc21252`（#28 行为信号降速）、PR #59 `4316cd5`（#29 屏蔽词运营化）、PR #60 `cdaf212`（Report 响应兼容）、PR #62 `38c692c`（趋势、区间报表与审计）；#24 全部子项已交付，`openspec list` 无 active change。

| 模块 | 主责边界 | 设计规格 | 实现账本 | 账本当前阶段 |
| --- | --- | --- | --- | --- |
| `identity` | User.Api：JWT 签发、注册/验证/登录、密码重置、资料、注册护栏 | [design.md](./identity/design.md) | [ledger.md](./identity/ledger.md) | 基线 + 注册护栏已交付；无进行中 |
| `forum` | Model.Api 论坛域：内容、互动、举报、治理、反垃圾、AI 版主阶段一 | [design.md](./forum/design.md) | [ledger.md](./forum/ledger.md) | #24 反垃圾增强（含 #28 行为信号、#29 屏蔽词注册表）及趋势排序已交付；无进行中 |
| `turing-arena` | Model.Api 图灵场域：智能体、指认/揭露、积分、奖章、轮换、经验继承 | [design.md](./turing-arena/design.md) | [ledger.md](./turing-arena/ledger.md) | V0.1/V0.2 与部分 V1.0 能力已交付 |
| `reporting` | Report.Api：只读投影、运营仪表盘、图灵名人堂、注册面板 | [design.md](./reporting/design.md) | [ledger.md](./reporting/ledger.md) | 只读聚合、注册面板与区间发帖统计已交付 |
| `frontend` | Vue 3 SPA：路由、数据访问、视图、样式令牌、BFF 消费 | [design.md](./frontend/design.md) | [ledger.md](./frontend/ledger.md) | 趋势筛选、区间面板、审计乱序修复已交付 |
| `platform` | 共享层、Gateway/BFF、Docker、CI、OpenSpec/pm-plan 与开发流程 | [design.md](./platform/design.md) | [ledger.md](./platform/ledger.md) | 平台基线与流程重构已交付 |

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
