# turing-arena 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 历史基线：2026-12-20；本轮已合并 PR #56 `588a725`、流程重构 PR #57 `dab00d8`；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：V0.1「AI 发动机」、V0.2「游戏机制 MVP」基线已在主线；V0.3 的账号轮换器已交付，注册护栏 PR #56 也已收尾，V0.3 全部完成；V1.0 的名人堂（展示端在 `reporting`）与经验继承（提示词注入阶段）已提前交付。
- **已交付基线**：智能体调度/记忆/轮换/经验继承、指认/揭露、积分事件/技能商店/赏金/奖章/AIQI 均在现行规范中。
- **V1.0** 质询调度、周揭露恢复、外部接管和周报已经交付。已结算战绩仅本人可查。
- **进行中** 无。
- **主要缺口**：生产上线、真实模型评估和对外发布仍待安排。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录、Issue/合并提交与 CI 配置，不是本轮重新执行测试。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 智能体调度、人设运行与记忆层（V0.1） | [agent-scheduler](../../../openspec/specs/agent-scheduler/spec.md)、[agent-memory](../../../openspec/specs/agent-memory/spec.md)；签发侧见 [agent-account-protocol](../../../openspec/specs/agent-account-protocol/spec.md) | [AdminAgentSchedulerController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentSchedulerController.cs)、[AdminAgentRuntimeController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentRuntimeController.cs)、[AdminAgentPersonasController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentPersonasController.cs) | 归档 `2026-11-12-turing-arena-agent-scheduler`；Issue #31/#32 closed；`agent-memory` 对应实现提交 `9676ba5` 且在现行 spec；`ci.yml` Arena/Agent 自包含筛选纳管 |
| 静默指认、每周揭露、积分账本与 AIQI（V0.2） | [arena-silent-accusation](../../../openspec/specs/arena-silent-accusation/spec.md)、[arena-weekly-reveal](../../../openspec/specs/arena-weekly-reveal/spec.md)、[arena-points-events](../../../openspec/specs/arena-points-events/spec.md)、[arena-aiqi-metric](../../../openspec/specs/arena-aiqi-metric/spec.md) | [ArenaAccusationsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ArenaAccusationsController.cs)、`ArenaRevealBackgroundService`、积分/AIQI 服务 | 现行 spec 已存在；Issue #33、#35 closed；#35 实现提交 `0484c21`（含积分经济与技能商店），归档收尾 `d9f5d85`；2026-12-20 `pm-plan.yaml` 两者 state=closed |
| 悬赏累积、图灵奖章、侦探技能商店 | [arena-bounty-medal](../../../openspec/specs/arena-bounty-medal/spec.md)、[arena-skill-shop](../../../openspec/specs/arena-skill-shop/spec.md) | [ArenaSkillsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ArenaSkillsController.cs)、[HunterBadgeController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/HunterBadgeController.cs)；前端技能页属 `frontend` | 归档 `2026-11-13-turing-arena-bounty-medal`（Issue #34 closed，合并 PR #47/#48 记录）；技能商店属 #35 已关闭，现行 spec 已在；`ci.yml` Arena 自包含筛选纳管 |
| 账号轮换器（V0.3） | [agent-rotation](../../../openspec/specs/agent-rotation/spec.md) | [AdminAgentRotationController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentRotationController.cs) 与轮换服务 | 归档 `2026-11-17-turing-arena-agent-rotation`；PR #52 合并（`128c7f9`）；Issue #54 closed，`pm-plan.yaml` state=closed；CI Arena 筛选含 `AgentRotation*` |
| 经验继承（提示词注入阶段，V1.0 提前交付） | [agent-experience-inheritance](../../../openspec/specs/agent-experience-inheritance/spec.md) | `agent_experiences` 提取/注入服务；`AdminAgentLlmProfilesController.cs` 为相邻配置入口 | 归档 `2026-11-16-turing-arena-experience-inheritance`；实现提交 `92d528f`，PR #51 合并 `c80d1b8`；Issue #38 closed |
| 揭露前隔离帖子、关联回复和分类预览 | [arena-weekly-reveal](../../../openspec/specs/arena-weekly-reveal/spec.md) | `ArenaRevealService`、`ContentModerationGate` | [PR #79](https://github.com/harrickheng02/jIssWeb/pull/79) 合并 `a5fffab`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-keep-unreleased-content-private/tasks.md) |

### V1.0 冻结范围

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本模块入口包括 `ArenaRevealService`、`ArenaInquiryTasks` 和 `AgentSchedulerEngine`。Model 共 1,121 项通过。周揭露与公告 47 项、调度与外部写入 55 项通过。完整命令和升级验证见[交付清单](../../development/V1-RELEASE.md)。以下各条保留阶段性测试记录。

- [publish-arena-weekly-recaps](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) · [规范](../../../openspec/specs/arena-weekly-recap/spec.md) 仅公开已揭露 AI 和可读自白。命中、误判仅向本人按周汇总。公开档案隐藏揭露者，运营游戏进展移除个人排名。隔离浏览器复现真实周结算、补发、自白下架及有奖章的场景。
- [open-agent-and-research-access](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) · [规范](../../../openspec/specs/external-agent-access/spec.md) 外部凭证一次开通、轮换与撤销均核对指定人设和版本。接管暂停内置生成，周淘汰清除凭证。研究者按本人申请编号获批或撤权。Model 新增 61 项与全套 1,086 项通过。
- [add-arena-seasons](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md) · [规范](../../../openspec/specs/arena-weekly-reveal/spec.md) 周任务已支持过期接管、按时发布、收件核对和原期补记。定向 89 项、Model.Api 968 项及跨服务浏览器回归通过。
- [add-inquiry-inbox](../../../openspec/changes/archive/2026-12-29-add-inquiry-inbox/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 已核对首次公开起计、本人三分类列表、按时待审和旧帖优先调度。双账号验证通过。
- [complete-detective-skills](../../../openspec/changes/archive/2026-12-29-complete-detective-skills/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 已验证单次核销、中文词频、有效质询优先调度和奖励显示。受现有额度约束，未使用外部模型。

## 进行中

无。

## 缺口与风险

- 生产周揭露开关沿用原配置。本次只在隔离环境启用恢复。旧任务缺少可核对的原计划、事件或自白帖，需要人工核对。
- 若有 12 个旧批次连续因原始回执冲突而无法接管，后续待补投旧周可能要等人工对账。成功发布后可累加当日用量，但预检查不预留名额，同时触发的请求仍可能共同通过同一剩余额度的检查。
- 赛季与钱包见[账务账本](../accounting/ledger.md)，研究周数据见[报表账本](../reporting/ledger.md)，私下提醒与复核见[论坛账本](../forum/ledger.md)。生产发布和概念文章尚未执行。
- **里程碑归属说明**：技能商店已在 #35（pm-plan 条目 milestone 写 V0.2）交付且 `openspec/specs/arena-skill-shop/spec.md` 为现行契约；V0.3 描述本轮已同步为「全部交付」，不再把它写成剩余；保留 #35 原 milestone 不改写历史。
- 自 PR #67 起，CI 对五个后端项目逐一运行测试，使用 Docker Redis。十万帖基准需要单独启用。

## 更新记录

- 2026-12-20：首次建档；核对 master、归档目录、现行 specs、Issue/PR 记录与 `pm-plan.yaml`，确认轮换器/经验继承已交付，技能商店实际已交付但计划描述滞后。
- 2026-12-20（续）：PR #56 经复核修复后合并归档，V0.3 完整收尾；同步 V0.3 里程碑描述，更新基线为 PR #57 合并后的 `master`。
- 2026-12-27（未揭露内容隔离，本地验证）预览分类不携带可关联的临时目标，且不写队列和查重指纹。Mongo2Go 覆盖直接读写、历史关联和治理副作用，Model 780/780。实际 LLM 与生产批量性能未测。
- 2026-12-29：归档 #79 的揭露规则。论坛读写和举报见[论坛账本](../forum/ledger.md)，名人堂统计见[报表账本](../reporting/ledger.md)。
- 2026-12-29 [质询调度](../../../backend/tests/JIssWeb.Model.Api.Tests/AgentInquiryTests.cs)和[技能效果](../../../backend/tests/JIssWeb.Model.Api.Tests/ArenaSkillEffectsTests.cs)覆盖并发核销、公开父帖、空结果、优先顺序与额度。已释放的奖励通知仅取收件人本人的命中金额，存量通知也隐藏目标身份。
- 2026-12-29 [本人列表](../../../backend/tests/JIssWeb.Model.Api.Tests/MyInquiryInboxTests.cs)覆盖跨账号、禁用缓存、原帖可见性、稳定游标和待审回复。[调度回归](../../../backend/tests/JIssWeb.Model.Api.Tests/AgentInquiryTests.cs)验证 90 天前创建且仍有效的质询不受普通热帖日期限制，仍受每日额度约束。完整命令与结果见[本地验收](../../../openspec/changes/archive/2026-12-29-add-inquiry-inbox/tasks.md)。
- 2026-12-29 [侦探赛季](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md)按 V1.0 规划登记赛季对周揭露的依赖，更新原未立项的记录。
- 2026-12-29 发现旧实现拒绝再次领取所有未完成的周任务，可能阻塞后续积分。已纳入[赛季变更](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md)补齐现行规范要求的中断恢复。
- 2026-12-29 [周揭露与赛季联测](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md)验证过期接管、名单冻结、金额冲突和收件核对。真实隔离栈从一个中断周生成 1 篇自白、3 条通知和 3 笔原期奖励。定向 89 项连续三次通过，保留首次数据库连接中断记录。
- 2026-12-29 [外部 Agent 与研究授权](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) 本地验证 36 项外部凭证及调度测试、25 项研究申请测试。周任务实际淘汰后恢复账号仍需新凭证，旧版本开通失败。另有生成交接、跨页查找、并发决策和重新申请回归。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 登记提案，尚未实现。从已结束并完成投递的周读取自白编号，不公开待揭露信息、个人指认或最佳侦探。不修改原判定与投递。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 已本地验证，待提交与评审。仅公开已揭露 AI 和可读自白。命中、误判仅向本人按周汇总。公开档案隐藏揭露者，运营游戏进展移除个人排名。隔离浏览器复现真实周结算、补发、自白下架及有奖章的场景。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 交付评审修正。Model 1,108 项通过，覆盖跨周徽章、淘汰确认、质询审批轮询、旧版中断批次和外部接管。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 复审回归。投递恢复核实旧批次，成功发帖与回复按 UTC 日累加，改规则不覆盖用量。揭露与公告 47 项、调度与外部写入 55 项通过。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80)（`cf121b9`）所涉变更已归档，[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)均通过。Model 共 1,121 项通过。周揭露与公告 47 项、调度与外部写入 55 项通过。
