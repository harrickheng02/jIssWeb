# reporting 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；`master` = `588a725`（PR #56 合并提交）。

## 当前状态

- **阶段**：Report.Api 基础只读服务、运营仪表盘与图灵名人堂已在主线；PR #56 的注册面板与用户库投影已合并入 master，等待归档同步。
- **已交付基线**：只读报表骨架、运营仪表盘（#36）、图灵名人堂/档案/AIQI 趋势（#37）。
- **进行中**：`registration-rollout-gate` 的注册流入投影（PR #56 已合并，主责 change 在 `identity`）；归档前暂列进行中，不重复计已交付。
- **主要缺口**：归档同步未做；Redis 实时计数与 Mongo 推导余量的极端场景偏差、容器实跑未验证列为残余风险。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录、Issue/PR 与 CI 配置，不是本轮重新执行测试。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 只读报表服务基础与统一只读边界 | [report-service](../../../openspec/specs/report-service/spec.md) | [Program.cs](../../../backend/src/JIssWeb.Report.Api/Program.cs)、[HealthController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/HealthController.cs) | 现行 spec 已存在；项目不引用 User/Model Api 程序集；`ci.yml` 已包含 Report.Api 自包含测试套件 |
| 图灵场运营仪表盘（#36） | [arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md) | [AdminArenaDashboardController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/AdminArenaDashboardController.cs)、[ArenaDashboardService.cs](../../../backend/src/JIssWeb.Report.Api/Services/ArenaDashboardService.cs) | 归档 `2026-11-14-turing-arena-ops-dashboard`；实现提交 `5b6a894`，PR #49 合并 `2ae8aba`，归档 `c5da98b`；Issue #36 closed；Report.Api 套件在 CI |
| 图灵名人堂、账号档案与 AIQI 趋势（#37，V1.0 提前交付） | [arena-hall-of-turing](../../../openspec/specs/arena-hall-of-turing/spec.md) | [ArenaHallOfTuringController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/ArenaHallOfTuringController.cs)、[ArenaHallOfTuringService.cs](../../../backend/src/JIssWeb.Report.Api/Services/ArenaHallOfTuringService.cs)、[IsAgentSubResolver.cs](../../../backend/src/JIssWeb.Report.Api/Services/IsAgentSubResolver.cs) | 归档 `2026-11-14-turing-arena-hall-of-turing`；实现提交 `6c42726`，PR #50 合并 `4e05a9b`；Issue #37 closed；Report.Api 套件在 CI |

## 进行中

| change / 范围 | 当前事实（核对日期与来源） | 尚未完成 | 下一步 |
| --- | --- | --- | --- |
| [registration-rollout-gate](../../../openspec/changes/registration-rollout-gate/tasks.md) 的 Report.Api 注册流入面板（主责 [identity 账本](../identity/ledger.md)；PR #56 已合并） | **2026-12-20 更新**：PR #56 已 MERGED（`588a725`，最终 head `be31233`，含复核修复）。实现：Mongo 服务端 `CountDocumentsAsync` 仅计数非智能体人类账号，不载入全量用户文档；面板含 `enabled`/`available`，关闭态余量 0，缺库/查询失败 `available=false`。Report.Api **42/42** 本地通过、CI SUCCESS。 | change 未归档、现行 report 契约未同步；暂不计已交付。Docker daemon 未运行，仅 `docker compose config` 静态验证通过。 | 归档 `registration-rollout-gate` 后把注册流入投影补入「已交付」行并登记归档路径与证据。 |

## 缺口与风险

- **已锁定投影陷阱**：最小 DTO 保留 `[BsonIgnoreExtraElements]`；改为服务端计数后不再反序列化全量用户文档。新增测试覆盖关闭态、智能体排除、缺库 `available=false/remaining=0`，本地 Report.Api 42/42 与 CI 均通过。
- **残余风险**：`remainingToday` 由 Mongo 中当日人类账号数推导，而非读取 User.Api 的 Redis 实时计数；并发超额（D4 已接受）或 Redis 记账失败时，两者可能短暂或不一致；`available=false` 只表示投影失败，不代表注册总闸故障。容器实跑未执行（Docker daemon 未运行），`docker compose config` 已确认 Report 侧同源 `REGISTRATION_*` 与 `Mongo__UserDatabaseName` 映射。
- **验证边界**：Report.Api 自包含套件在 CI 中；本轮最终提交 `be31233` CI SUCCESS，本地重跑 42/42；不把历史环境性用例表述为全量通过。
- 未发现属于本模块的其他 active change。

## 更新记录

- 2026-12-20：首次建档；按现行 spec、归档/合并记录与 PR #56 状态回填，将注册投影仅记为进行中。
- 2026-12-20（续）：PR #56 经复核修复后合并（`588a725` / `be31233`），记录面板口径修复、42/42 实测与残余风险；归档后移入已交付。
