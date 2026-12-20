# 模块地图与进度入口

> **怎么读**：先读本页定位模块 → 读该模块的 `design.md` 与 `ledger.md` → 再读相关的现行 `openspec/specs/` 与 active change。
> **流程权威**：[docs/development/WORKFLOW.md](../development/WORKFLOW.md)。账本只记有证据的事实；本页只是导航与快照，详情以账本和 git/PR 为准。
> **最近盘点**：2026-12-20（Asia/Shanghai）。基线 `master` = `588a725`（PR #56 合并提交）；当前工作分支 `chore/docs-driven-workflow`（流程重构待合并）。

| 模块 | 主责边界 | 设计规格 | 实现账本 | 账本当前阶段 |
| --- | --- | --- | --- | --- |
| `identity` | User.Api：JWT 签发、注册/验证/登录、密码重置、资料、注册护栏 | [design.md](./identity/design.md) | [ledger.md](./identity/ledger.md) | PR #56 已合并；待归档后计入已交付 |
| `forum` | Model.Api 论坛域：内容、互动、举报、治理、反垃圾、AI 版主阶段一 | [design.md](./forum/design.md) | [ledger.md](./forum/ledger.md) | 基线稳定；若干 M3 增强待开始 |
| `turing-arena` | Model.Api 图灵场域：智能体、指认/揭露、积分、奖章、轮换、经验继承 | [design.md](./turing-arena/design.md) | [ledger.md](./turing-arena/ledger.md) | V0.1/V0.2 与部分 V1.0 能力已交付 |
| `reporting` | Report.Api：只读投影、运营仪表盘、图灵名人堂、注册面板 | [design.md](./reporting/design.md) | [ledger.md](./reporting/ledger.md) | 只读聚合已交付；注册面板已合并待归档 |
| `frontend` | Vue 3 SPA：路由、数据访问、视图、样式令牌、BFF 消费 | [design.md](./frontend/design.md) | [ledger.md](./frontend/ledger.md) | 基线稳定；注册 UI 已合并待归档 |
| `platform` | 共享层、Gateway/BFF、Docker、CI、OpenSpec/pm-plan 与开发流程 | [design.md](./platform/design.md) | [ledger.md](./platform/ledger.md) | 平台基线已交付；流程重构进行中 |

## 2026-12-20 进度快照

- **当前主线（V0.3「可运营」）**：运营仪表盘（#36）、账号轮换器（#54）、AI 版主阶段一（#55）均已合并并归档；侦探技能商店已随 #35（积分经济）交付并有现行规范。**小范围开放注册的 PR #56 已于 2026-12-20 合并（merge commit `588a725`，最终 head `be31233`）**：CI `50608718377` 的 Backend、Frontend 均 SUCCESS，本地重跑 User.Api 46/46、Report.Api 42/42、前端 79/79 与构建均通过；**代码已进 master，尚待归档并同步现行 spec**，按账本口径归档前仍列「进行中」。
- **进度口径修正**：`registration-rollout-gate/tasks.md` 原先不实的合并/归档勾选已拆为真实状态并随 PR #56 合入；`pm-plan.yaml` 的 V0.3 里程碑描述仍把技能商店与注册写作剩余，归档后立即同步。
- **下一动作**：合并本流程重构 PR（让新账本与 CI 文档门禁生效）→ 归档 `registration-rollout-gate` 并同步现行 spec → 把注册护栏、注册面板、注册 UI 移入各模块「已交付」→ 同步 V0.3 里程碑与 pm-plan/Issue。
- **仍开放的规划项**：M3 的 #6、#9、#18、#24、#28、#29（来自 2026-12-20 的 GitHub 与 `pm-plan.yaml` 核对）。V1.0 的 #37 图灵名人堂、#38 经验继承已提前交付；V1.0 其余条目仍只在里程碑描述中，不能算已开始。
- **验证边界**：PR #56 最终提交 `be31233` 的 Backend、Frontend CI 均通过；本地针对性重跑见各模块账本。Docker daemon 当前未运行，只做了 `docker compose config` 静态校验，未做容器实跑；浏览器黄金路径仍无自动化 E2E 门禁。后端门禁仍是自包含筛选套件，不代表仓库全部历史测试都已通过；详见 [platform 账本](./platform/ledger.md)。

## 维护约定

1. 新模块：复制 [`module-design.md`](../development/templates/module-design.md) 与 [`module-ledger.md`](../development/templates/module-ledger.md)，创建 `docs/modules/<module>/design.md`、`ledger.md`，并在上表登记。
2. 施工中：每个 active change 必须至少登记在一个模块账本的「进行中」；`npm run workflow:check` 检查双文件、必需章节、相对链接和 active change 覆盖率。
3. 合并后才算已交付：归档同步现行 spec 后，更新模块账本与快照；不要把 PR 已开写成已交付。
