# 模块地图与进度入口

> **怎么读**：先读本页定位模块 → 读该模块的 `design.md` 与 `ledger.md` → 再读相关的现行 `openspec/specs/`。有 active change 时再读其 `openspec/changes/<change>/`。
> **流程权威**：[docs/development/WORKFLOW.md](../development/WORKFLOW.md)。账本只记有证据的事实；本页只是导航与快照，详情以账本和 git/PR 为准。
> **最近盘点**：2026-12-20（Asia/Shanghai）。已合并基线：PR #56 `588a725`（注册护栏）、PR #57 `dab00d8`（流程重构）、收尾归档 `5fd28f6`、PR #58 `fc21252`（#28 行为信号降速）；当前开发分支 `feat/forum-blocked-words` 正在施工 #29 屏蔽词运营化（`forum-blocked-words-operational` 为唯一 active change）。

| 模块 | 主责边界 | 设计规格 | 实现账本 | 账本当前阶段 |
| --- | --- | --- | --- | --- |
| `identity` | User.Api：JWT 签发、注册/验证/登录、密码重置、资料、注册护栏 | [design.md](./identity/design.md) | [ledger.md](./identity/ledger.md) | 基线 + 注册护栏已交付；无进行中 |
| `forum` | Model.Api 论坛域：内容、互动、举报、治理、反垃圾、AI 版主阶段一 | [design.md](./forum/design.md) | [ledger.md](./forum/ledger.md) | #28 行为信号已交付；#29 屏蔽词运营化进行中 |
| `turing-arena` | Model.Api 图灵场域：智能体、指认/揭露、积分、奖章、轮换、经验继承 | [design.md](./turing-arena/design.md) | [ledger.md](./turing-arena/ledger.md) | V0.1/V0.2 与部分 V1.0 能力已交付 |
| `reporting` | Report.Api：只读投影、运营仪表盘、图灵名人堂、注册面板 | [design.md](./reporting/design.md) | [ledger.md](./reporting/ledger.md) | 只读聚合 + 注册面板已交付 |
| `frontend` | Vue 3 SPA：路由、数据访问、视图、样式令牌、BFF 消费 | [design.md](./frontend/design.md) | [ledger.md](./frontend/ledger.md) | 基线 + 注册 UI 已交付 |
| `platform` | 共享层、Gateway/BFF、Docker、CI、OpenSpec/pm-plan 与开发流程 | [design.md](./platform/design.md) | [ledger.md](./platform/ledger.md) | 平台基线与流程重构已交付 |

## 2026-12-20 进度快照

- **V0.3「可运营」已收尾**：运营仪表盘（#36）、账号轮换器（#54）、AI 版主阶段一（#55）此前已交付；侦探技能商店随 #35 交付；小范围开放注册 PR #56 经复核修复（`be31233`）后于本日合并（`588a725`），归档为 `2026-12-20-registration-rollout-gate`，现行契约 `openspec/specs/registration-gate/spec.md`。`pm-plan.yaml` 的 V0.3 描述已同步为全部交付。
- **流程重构已交付**：文档驱动、账本追踪、测试护栏流程经 PR #57 合并（`dab00d8`），CI run `50609425200` 的 Backend、Frontend、Workflow docs 三项全绿；归档为 `2026-12-20-docs-driven-development-workflow`，现行契约 `openspec/specs/development-workflow/spec.md`。六模块 design/ledger 双文件、OpenSpec/提示词/规则/PR 模板、零依赖校验器与 CI 文档 job 均已生效。
- **当前 M3 推进**：#24 change-D / Issue #28「行为信号降速」已于本日经 PR #58 合并 `fc21252` 并归档（现行 `forum-behavior-signals`，CI run `50618796795` 三项全绿；本地新增 17 条后端回归与 3 条前端错误映射测试）。#24 仅剩 change-E / Issue #29「屏蔽词运营化」（Mongo 注册表、CRUD、TTL 热刷新、治理台管理页与静态词迁移）待推进；未交付前父 #24 保持 open。
- **验证边界**：PR #56 最终提交 `be31233` 的 Backend、Frontend CI 均通过；本地实测 User.Api 46/46、Report.Api 42/42、前端 `vue-tsc` + 79/79 Vitest + 构建、解决方案构建 0 警告 0 错误、Compose 静态配置校验通过。Docker daemon 当前未运行，未做容器实跑；浏览器黄金路径无自动化 E2E，本次未人工执行。后端门禁仍是自包含筛选套件，不代表仓库全部历史测试都已通过；详见 [platform 账本](./platform/ledger.md)。

## 维护约定

1. 新模块：复制 [`module-design.md`](../development/templates/module-design.md) 与 [`module-ledger.md`](../development/templates/module-ledger.md)，创建 `docs/modules/<module>/design.md`、`ledger.md`，并在上表登记。
2. 施工中：每个 active change 必须至少登记在一个模块账本的「进行中」；`npm run workflow:check` 检查双文件、必需章节、相对链接和 active change 覆盖率。
3. 合并后才算已交付：归档同步现行 spec 后，更新模块账本与快照；不要把 PR 已开写成已交付。
