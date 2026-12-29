# 报表与只读聚合（reporting）设计规格

> 状态：生效
> 模块标识：`reporting`
> 实现账本：[ledger.md](./ledger.md)
> 最后校准：2026-12-29

## 目标与非目标

- **目标**：以独立只读 API 为主体提供运营与展示投影：运营仪表盘、图灵名人堂/档案/AIQI 趋势，以及注册流入面板（V0.3 已交付）。
- **非目标**：不写业务数据、不做权限/业务规则裁决（除读接口所需的角色声明保护）、不通过 HTTP 调 User/Model Api 拼数据、不承载论坛举报工单写入（属 `forum`）。不改其他 API 的领域行为。

## 模块边界与公共接口

[研究下载](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/design.md)只读核对获批的人类申请，周任务完成、到达公开时间且投递名单已移除后，才输出该周指认结果汇总。按上海周一查询，最多 52 周。不同指认者、被指认账号均至少 5 个才公开一行，命中与误判分组任一不足则同时隐藏两列。

- **所有权**：`backend/src/JIssWeb.Report.Api` 的 [AdminArenaDashboardController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/AdminArenaDashboardController.cs)、[ArenaHallOfTuringController.cs](../../../backend/src/JIssWeb.Report.Api/Controllers/ArenaHallOfTuringController.cs)、[ArenaDashboardService.cs](../../../backend/src/JIssWeb.Report.Api/Services/ArenaDashboardService.cs)、[ArenaHallOfTuringService.cs](../../../backend/src/JIssWeb.Report.Api/Services/ArenaHallOfTuringService.cs)、`Models/`。
- **依赖边界**：项目只引用 `JIssWeb.Common` / `Application` / `Infrastructure`，不得引用 `JIssWeb.User.Api` 或 `JIssWeb.Model.Api` 程序集，也不得为这些投影引入服务间 HTTP 客户端。
- **公共接口**：
  - #6 区间报表（[community-period-report](../../../openspec/specs/community-period-report/spec.md)）：[CommunityPeriodReportController](../../../backend/src/JIssWeb.Report.Api/Controllers/CommunityPeriodReportController.cs) 提供 `GET /api/report/community/posts?fromUtc=…&toUtc=…`。只认管理员，因 Report.Api 无法核实版主是否具有全部板块授权。时间必须为 UTC Z，支持秒与 1–3 位小数秒，区间左闭右开、最长 31 天。
  - `GET /api/report/arena-dashboard`：需 `moderator/admin` 的运营聚合（现行 [arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md)）。
  - `GET /api/report/arena/hall-of-turing` 及档案/AIQI 趋势匿名只读接口（现行 [arena-hall-of-turing](../../../openspec/specs/arena-hall-of-turing/spec.md)）。
  - 基础报表服务边界见 [report-service](../../../openspec/specs/report-service/spec.md)。
  - [registration-gate](../../../openspec/specs/registration-gate/spec.md) — 仪表盘注册流入面板：只统计非智能体账号、Mongo 服务端计数、`enabled` / `available` 口径（现行）。

## 数据与一致性

[图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/design.md)提供公开周报和人类账号本人战绩两个只读接口。公开结果只含已投递的周与可读自白，独立查询的本人汇总不返回目标。名人堂不读取积分事件生成揭露者代号或人数。游戏进展按本周指认总次数和传说级猎物总数直接计数，保留下次揭露时间。

- 只读投影可配置地读取各业务库的集合（如 `jissweb_model`、`Mongo:UserDatabaseName` 默认 `jissweb_user`）；以 DTO 字段投影，不把其他服务的完整领域模型当依赖。
- 最小 DTO 必须显式忽略未映射字段（如 `[BsonIgnoreExtraElements]`），避免用户文档附加字段导致驱动反序列化失败后静默降级为零值。新增投影 DTO 要有对应缺失/额外字段回归测试。
- [名人堂](../../../backend/src/JIssWeb.Report.Api/Services/ArenaHallOfTuringService.cs)时间线、卡片和互动统计只读已发布的帖子。展示回复时同时检查自身和父帖的公开状态。父帖可以属于其他作者。
- 名人堂只返回已 `eliminated` 且 `MedalAwardedAtUtc` 非空的账号，按获奖时间倒序；活跃幸存者只允许匿名聚合计数；按[隐私修订](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/specs/arena-hall-of-turing/spec.md)移除原有的猎手代号，卡片与档案不得关联到揭露者。注册面板（待生效）需本地日期口径与 `Registration:TimeZoneId` 对齐。
- [区间统计](../../../backend/src/JIssWeb.Report.Api/Services/CommunityPeriodReportService.cs)按创建时间和查询时的 `State=published` 计数。作者 ID 命中非空智能体用户 ID 即为 AI。无数据返回空数组，有数据仅返回一个含区间、总量、AI 和人类发帖量的汇总项。旧面板继续按本周起点读取全部状态。
- 读失败/源库缺失按契约降级；不得为了面板补齐而反向写入业务库。

- 研究下载在授权核对之间分批查询用户库的账号主键，只将双方均存在的不同账号之间的事件纳入次数和人数。当前周的去重集合不跨周保留。周报在作者分组前排除空白标题和正文。公开趋势及运营面板只取已核对来源周且对应批次均已投递的指标。

## 并发与性能约束

- 所有投影接口纯只读、无跨服务串行调用；Report.Api 可用性不依赖 User.Api/Model.Api 可达。多面板聚合应避免重复昂贵全表扫描，按现有服务/索引约束实现。
- 区间统计按 `State + CreatedAtUtc` 过滤并在 MongoDB 按作者分组，流式处理计数；只投影智能体 ID 并用集合去重。名册读取和帖子聚合为独立的只读操作，名册变化时不保证跨集合快照一致。
- 未定义独立 p95 延迟 SLO。新增面板或趋势查询时需说明数据量级、索引/查询边界与降级，且不能把写入或业务裁决带入 Report.Api。

## 规格与账本

- 施工前读 [实现账本](./ledger.md)、相关现行 spec 与 active delta；合并归档后再把增量移入现行契约并更新账本。
- 注册面板已随 PR #56 合并并纳入现行 [registration-gate](../../../openspec/specs/registration-gate/spec.md) 契约；后续调整须通过新 change 修订现行 spec。
