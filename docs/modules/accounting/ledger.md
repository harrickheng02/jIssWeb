# 侦探积分与技能账务实现账本

[设计规格](./design.md)

## 当前状态

Accounting.Api 的旧周核验、技能订单、季度归档和迟到补记已随本批交付。

## 已交付

原有 #35 归档依据见[图灵场账本](../turing-arena/ledger.md)和[技能规范](../../../openspec/specs/arena-skill-shop/spec.md)。此处不重复统计。

### V1.0 冻结范围

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本模块入口包括 `ArenaPointsConsumerService`、`ArenaAiqiBatchService`、`ArenaSkillService` 和 `ArenaSeasonService`。Accounting 87 项通过，消费与指标回归连续通过 8 轮。完整命令和升级验证见[交付清单](../../development/V1-RELEASE.md)。以下各条保留阶段性测试记录。

- [add-arena-seasons](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md) · [规范](../../../openspec/specs/arena-seasons/spec.md) 按实际指认收支统计月、季战绩，匿名同分榜、季末归档、迟到补记和发布后入账已实现。账务 72 项及跨服务浏览器回归通过。
- [recover-detective-orders](../../../openspec/changes/archive/2026-12-29-recover-detective-orders/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 本人订单、同号去重、付款后中断补发和游标分页已实现。账务 62 项和双账号浏览器回归通过。
- [complete-detective-skills](../../../openspec/changes/archive/2026-12-29-complete-detective-skills/tasks.md) · [规范](../../../openspec/specs/arena-points-events/spec.md) 已通过 46 项账务测试。覆盖原始事件、失败恢复、护盾单次抵扣、余额明细、并发购买、月度衰减和热身包资格。

## 进行中

无。

## 缺口与风险

新结算事件支持中断续跑。旧版提前写入的完成记录不能证明历史余额或流水完整，未自动回填。新订单可恢复扣款后的跨集合中断。原揭露批次缺失或事件归属不明时暂停相应位点以后的入账。归档中断可重算，历史异常、持续存储故障、月度衰减和热身包执行中断仍需对账。尚未验证生产流量。

## 更新记录

- 2026-12-29 登记账务模块，发现生产者与消费者时间字段不一致，原测试仅使用消费方模型。
- 2026-12-29 [账务回归](../../../backend/tests/JIssWeb.Accounting.Api.Tests/ArenaPointsApiTests.cs)和[消费回归](../../../backend/tests/JIssWeb.Accounting.Api.Tests/ArenaPointsConsumerTests.cs)覆盖原始 BSON、库存与并发扣费。原先三项失败，调整后 34 项通过，含库存写入失败回退。
- 2026-12-29 [消费中断测试](../../../backend/tests/JIssWeb.Accounting.Api.Tests/ArenaPointsConsumerTests.cs)使用临时库拒绝余额、流水或完成写入，覆盖并发重放、原余额补记和跨批恢复。[月度衰减](../../../backend/tests/JIssWeb.Accounting.Api.Tests/ArenaPointsDecayTests.cs)与[热身包](../../../backend/tests/JIssWeb.Accounting.Api.Tests/ArenaAiqiBatchTests.cs)覆盖变更前到账和扣款。
- 2026-12-29 [订单测试](../../../backend/tests/JIssWeb.Accounting.Api.Tests/SkillOrderTests.cs)覆盖并发、原单重放、补发、已使用状态、独立查询和分页。[双账号验收](../../../scripts/e2e/skills.mjs)实际拒写护盾流水，恢复后自动到账，只有一笔扣款和一份库存。
- 2026-12-29 [侦探赛季](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md)用户确认按季度归档，保留可消费积分。核对已归档的周揭露条件发现消费者仍会提前领取消费。
- 2026-12-29 [侦探赛季验收](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md)覆盖实际收支、匿名名次、UTC 边界、跨年、迟到补记与归档重跑。隔离浏览器中核对作者得分 295、余额 105，读者上季补记 65、本季无名次、余额 65。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 交付评审修正。积分消费者、衰减、订单、赛季与指标 83 项通过。复现了旧编号晚到漏账、异常订单误写和未发布周提前统计，已修正。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 复审回归。回查发现未放行事件后保留同页后续编号，旧周等待 Model 确认投递。消费与 AIQI 共 41 项连续通过 8 轮，Accounting 全部 87 项通过。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80)（`cf121b9`）所涉变更已归档，[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)均通过。Accounting 87 项通过，消费与指标回归连续通过 8 轮。
