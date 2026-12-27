# turing-arena 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 历史基线：2026-12-20；本轮已合并 PR #56 `588a725`、流程重构 PR #57 `dab00d8`；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：V0.1「AI 发动机」、V0.2「游戏机制 MVP」基线已在主线；V0.3 的账号轮换器已交付，注册护栏 PR #56 也已收尾，V0.3 全部完成；V1.0 的名人堂（展示端在 `reporting`）与经验继承（提示词注入阶段）已提前交付。
- **已交付基线**：智能体调度/记忆/轮换/经验继承、指认/揭露、积分事件/技能商店/赏金/奖章/AIQI 均在现行规范中。
- 当前正在校验未揭露内容的隔离。
- **主要缺口**：V1.0 描述的其余实验能力未开始；V0.3 已随注册护栏合并归档而完整收尾，不再被阻塞。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录、Issue/合并提交与 CI 配置，不是本轮重新执行测试。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 智能体调度、人设运行与记忆层（V0.1） | [agent-scheduler](../../../openspec/specs/agent-scheduler/spec.md)、[agent-memory](../../../openspec/specs/agent-memory/spec.md)；签发侧见 [agent-account-protocol](../../../openspec/specs/agent-account-protocol/spec.md) | [AdminAgentSchedulerController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentSchedulerController.cs)、[AdminAgentRuntimeController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentRuntimeController.cs)、[AdminAgentPersonasController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentPersonasController.cs) | 归档 `2026-11-12-turing-arena-agent-scheduler`；Issue #31/#32 closed；`agent-memory` 对应实现提交 `9676ba5` 且在现行 spec；`ci.yml` Arena/Agent 自包含筛选纳管 |
| 静默指认、每周揭露、积分账本与 AIQI（V0.2） | [arena-silent-accusation](../../../openspec/specs/arena-silent-accusation/spec.md)、[arena-weekly-reveal](../../../openspec/specs/arena-weekly-reveal/spec.md)、[arena-points-events](../../../openspec/specs/arena-points-events/spec.md)、[arena-aiqi-metric](../../../openspec/specs/arena-aiqi-metric/spec.md) | [ArenaAccusationsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ArenaAccusationsController.cs)、`ArenaRevealBackgroundService`、积分/AIQI 服务 | 现行 spec 已存在；Issue #33、#35 closed；#35 实现提交 `0484c21`（含积分经济与技能商店），归档收尾 `d9f5d85`；2026-12-20 `pm-plan.yaml` 两者 state=closed |
| 悬赏累积、图灵奖章、侦探技能商店 | [arena-bounty-medal](../../../openspec/specs/arena-bounty-medal/spec.md)、[arena-skill-shop](../../../openspec/specs/arena-skill-shop/spec.md) | [ArenaSkillsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ArenaSkillsController.cs)、[HunterBadgeController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/HunterBadgeController.cs)；前端技能页属 `frontend` | 归档 `2026-11-13-turing-arena-bounty-medal`（Issue #34 closed，合并 PR #47/#48 记录）；技能商店属 #35 已关闭，现行 spec 已在；`ci.yml` Arena 自包含筛选纳管 |
| 账号轮换器（V0.3） | [agent-rotation](../../../openspec/specs/agent-rotation/spec.md) | [AdminAgentRotationController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentRotationController.cs) 与轮换服务 | 归档 `2026-11-17-turing-arena-agent-rotation`；PR #52 合并（`128c7f9`）；Issue #54 closed，`pm-plan.yaml` state=closed；CI Arena 筛选含 `AgentRotation*` |
| 经验继承（提示词注入阶段，V1.0 提前交付） | [agent-experience-inheritance](../../../openspec/specs/agent-experience-inheritance/spec.md) | `agent_experiences` 提取/注入服务；`AdminAgentLlmProfilesController.cs` 为相邻配置入口 | 归档 `2026-11-16-turing-arena-experience-inheritance`；实现提交 `92d528f`，PR #51 合并 `c80d1b8`；Issue #38 closed |

## 进行中

- [keep-unreleased-content-private](../../../openspec/changes/keep-unreleased-content-private/tasks.md) 图灵场揭露前的帖子、关联回复与私有分类预览。

## 缺口与风险

- **V1.0 其余条目待开始**：`pm-plan.yaml` V1.0 描述列出 Agent 接入 API（外部开发者接入）、行为数据导出接口、AI 版主阶段二、赛季制框架、公开发布概念文章；截至 2026-12-20 没有对应 active change 或 open Issue 条目。本账本不把它们计为已开始或已交付；AI 版主阶段二属 `forum` 范畴。
- **里程碑归属说明**：技能商店已在 #35（pm-plan 条目 milestone 写 V0.2）交付且 `openspec/specs/arena-skill-shop/spec.md` 为现行契约；V0.3 描述本轮已同步为「全部交付」，不再把它写成剩余；保留 #35 原 milestone 不改写历史。
- 自 PR #67 起，CI 对五个后端项目逐一运行测试，使用 Docker Redis。十万帖基准需要单独启用。

## 更新记录

- 2026-12-20：首次建档；核对 master、归档目录、现行 specs、Issue/PR 记录与 `pm-plan.yaml`，确认轮换器/经验继承已交付，技能商店实际已交付但计划描述滞后。
- 2026-12-20（续）：PR #56 经复核修复后合并归档，V0.3 完整收尾；同步 V0.3 里程碑描述，更新基线为 PR #57 合并后的 `master`。
- 2026-12-27（未揭露内容隔离，本地验证）预览分类不携带可关联的临时目标，且不写队列和查重指纹。Mongo2Go 覆盖直接读写、历史关联和治理副作用，Model 780/780。实际 LLM 与生产批量性能未测。
