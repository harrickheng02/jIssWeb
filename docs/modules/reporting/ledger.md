# reporting 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；本轮已合并 PR #56 `588a725`（最终 head `be31233`）；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：Report.Api 基础只读服务、运营仪表盘、图灵名人堂与注册流入面板均已合并并纳入现行规范。
- **已交付基线**：管理员区间报表、只读报表骨架、运营仪表盘（#36）、图灵名人堂/档案/AIQI 趋势（#37）、注册流入面板（#56）。
- **V1.0** 周报、本人战绩、研究导出和名人堂隐私边界已归档。运营游戏进展仅提供汇总。
- **进行中** 无。
- **主要缺口**：仪表盘余量是 Mongo 推导值而非实时 Redis 计数，极端场景存在偏差；隔离容器和仪表盘的验证范围见下。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录、Issue/PR 与 CI 配置。历史条目不是本轮重新测试；本轮实测见注册流入面板证据行。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 只读报表服务基础与统一只读边界 | [report-service](../../../openspec/specs/report-service/spec.md) | [Program.cs](../../../backend/src/JIssWeb.Report.Api/Program.cs)、[HealthController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/HealthController.cs) | 现行 spec 已存在；项目不引用 User/Model Api 程序集；`ci.yml` 已包含 Report.Api 自包含测试套件 |
| 图灵场运营仪表盘（#36） | [arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md) | [AdminArenaDashboardController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/AdminArenaDashboardController.cs)、[ArenaDashboardService.cs](../../../backend/src/JIssWeb.Report.Api/Services/ArenaDashboardService.cs) | 归档 `2026-11-14-turing-arena-ops-dashboard`；实现提交 `5b6a894`，PR #49 合并 `2ae8aba`，归档 `c5da98b`；Issue #36 closed；Report.Api 套件在 CI |
| 图灵名人堂、账号档案与 AIQI 趋势（#37，V1.0 提前交付） | [arena-hall-of-turing](../../../openspec/specs/arena-hall-of-turing/spec.md) | [ArenaHallOfTuringController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/ArenaHallOfTuringController.cs)、[ArenaHallOfTuringService.cs](../../../backend/src/JIssWeb.Report.Api/Services/ArenaHallOfTuringService.cs)、[IsAgentSubResolver.cs](../../../backend/src/JIssWeb.Report.Api/Services/IsAgentSubResolver.cs) | 归档 `2026-11-14-turing-arena-hall-of-turing`；实现提交 `6c42726`，PR #50 合并 `4e05a9b`；Issue #37 closed；Report.Api 套件在 CI |
| **注册流入面板（V0.3，随 PR #56）**：仅非智能体人类账号、Mongo 服务端计数、`enabled` / `available`、关闭态余量 0、投影失败显式不可用 | [registration-gate](../../../openspec/specs/registration-gate/spec.md) 的 Dashboard 条款 | [ArenaDashboardService.cs](../../../backend/src/JIssWeb.Report.Api/Services/ArenaDashboardService.cs)、[ArenaDashboardModels.cs](../../../backend/src/JIssWeb.Report.Api/Models/ArenaDashboardModels.cs)、[RegistrationDashboardOptions.cs](../../../backend/src/JIssWeb.Report.Api/Models/RegistrationDashboardOptions.cs)、[DashboardUser.cs](../../../backend/src/JIssWeb.Report.Api/Models/DashboardUser.cs) | PR #56 合并 `588a725`（`be31233` 复核修复：`CountDocumentsAsync` 不载全量用户文档，排除 `IsAgentAccount=true`，关闭/缺库口径修正）；归档 [2026-12-20-registration-rollout-gate](../../../openspec/changes/archive/2026-12-20-registration-rollout-gate/tasks.md)；本地 Report.Api **42/42**、CI `50608718377` Backend/Frontend SUCCESS；`docker compose config` 确认同源配置与用户库映射 |
| 管理员区间报表 | [community-period-report](../../../openspec/specs/community-period-report/spec.md) | [CommunityPeriodReportController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/CommunityPeriodReportController.cs) | [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，[归档](../../../openspec/changes/archive/2026-12-27-add-community-period-report/tasks.md)，Report 55/55，隔离网关 6/6。 |
| 名人堂时间线和互动统计只含公开内容 | [arena-hall-of-turing](../../../openspec/specs/arena-hall-of-turing/spec.md) | `ArenaHallOfTuringService` | [PR #79](https://github.com/harrickheng02/jIssWeb/pull/79) 合并 `a5fffab`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-keep-unreleased-content-private/tasks.md) |

### V1.0 冻结范围

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本模块入口包括 `ArenaWeeklyRecapService`、`ResearchWeeklyExportService`、`ArenaDashboardService` 和 `ArenaHallOfTuringService`。Report 146 项通过，已核对旧周隔离和聚合样本口径。完整命令和升级验证见[交付清单](../../development/V1-RELEASE.md)。以下各条保留阶段性测试记录。

- [publish-arena-weekly-recaps](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) · [规范](../../../openspec/specs/arena-weekly-recap/spec.md) 公开周报与本人战绩分开查询，名人堂和档案不再关联揭露者，运营游戏进展仅返回汇总。Report 全量 137 项通过，含 ArenaReadPrivacyTests 与 ArenaWeeklyRecapTests。
- [open-agent-and-research-access](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) · [规范](../../../openspec/specs/research-weekly-export/spec.md) 只读下载同时核对授权、已公开周和整批投递结束。按双侧 5 个不同账号保护整行和互补列。研究导出 37 项、Report 全量 94 项及浏览器文件核对通过。

## 进行中

无。

## 缺口与风险

- **余量口径偏差**：`remainingToday` 由 Mongo 中当日人类账号数推导，而非读取 User.Api 的 Redis 实时计数；D4 的并发超限（已接受）或 Redis 记账失败时两者可能短暂或不一致。`available=false` 只表示投影失败，不代表注册总闸故障；需要精确对账时以 User.Api 状态端点和 Redis 为准，或后续立项统一计数源。
- **隐私/性能已修复并有测试锁定**：不再反序列化含密码字段的全量用户文档；服务端三次人类账号计数（今日/其中已验证/全库未验证）+ `[BsonIgnoreExtraElements]` 保留。相关测试覆盖关闭态、智能体排除、缺库 `available=false/remaining=0` 与既有今日流入/水位。
- **验证边界**：隔离 `jissweb-smoke` Compose 栈运行时冒烟已验证管理员 JWT 直接读 Report 端口仪表盘返回 `registration={available:true,enabled:true,todayRegistered:4,todayVerified:0,pendingVerification:4,dailyCap:4,remainingToday:0}`，与网关注册实测一致（详见 [platform 账本](../platform/ledger.md)）。另见[PR #60 验证记录](../../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)中的 Chrome 注册流入卡片验收。`docker compose config` 只证明声明映射正确；Report.Api 自包含套件 CI 通过、本地重跑 42/42，不把历史环境性用例表述为全量通过。
- 区间统计仅计当前已发布帖，与旧周报按本周起点读取全部状态的口径有差异。本次未进行大规模名册压测或生产查询计划分析。

## 更新记录

- 2026-12-20：首次建档；按现行 spec、归档/合并记录与 PR #56 状态回填，将注册投影仅记为进行中。
- 2026-12-20（续一）：PR #56 经复核修复后合并（`588a725` / `be31233`），记录面板口径修复、42/42 实测与残余风险；归档后移入已交付。
- 2026-12-20（续二）：变更归档并同步现行 `registration-gate` 契约；注册流入面板移入「已交付」，登记归档/PR/CI/本地测试证据。
- 2026-12-27：四个只读端点的前端适配已随 PR #60 归档，主责见 [frontend 账本](../frontend/ledger.md)。Report.Api 的响应、鉴权与统计口径保持不变。
- 2026-12-27：登记 #6 区间报表提案，旧周报及前端保持原状。
- 2026-12-27：#6 新增区间报表，13 项新增测试先全部返回 404，实施后 Report 55/55 通过，解决方案构建 0 警告 0 错误，隔离网关验证通过。原周报、授权与前端不变。
- 2026-12-27：[PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，同步管理员区间报表。验证命令、范围与限制见上方归档。
- 2026-12-27（未揭露内容隔离，本地验证）卡片和档案仅计入公开帖子，回复按父帖状态联查。名人堂新增 2 项均先复现问题，修复后专项 14/14，Report 全量 57/57。未重写历史数据。
- 2026-12-29：归档 #79 名人堂查询。关联回复需有已公开父帖，公开范围专项 14/14，未验证生产规模的联查性能。
- 2026-12-29 [外部 Agent 与研究授权](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) 用中断批次复现任务完成但尚未放行自白帖就出现统计行。下载现等临时投递名单删除。37 项研究导出回归通过，包括授权变更、周界、过滤小样本和表头。未评估线上数据量或外部信息的关联风险。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 登记提案，尚未实现。提供公开周报和人类账号本人战绩两个只读接口。公开结果只含已投递的周与可读自白，独立查询的本人汇总不返回目标。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 已本地验证，待提交与评审。公开周报与本人战绩分开查询，名人堂和档案不再关联揭露者，运营游戏进展仅返回汇总。Report 全量 137 项通过，含 ArenaReadPrivacyTests 与 ArenaWeeklyRecapTests。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 交付评审修正。Report 146 项通过，覆盖真实样本、旧批次隔离、空白自白和来源周缺失的历史指标。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80)（`cf121b9`）所涉变更已归档，[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)均通过。Report 146 项通过，已核对旧周隔离和聚合样本口径。
