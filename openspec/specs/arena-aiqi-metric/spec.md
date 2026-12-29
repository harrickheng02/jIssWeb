## Purpose

本规范为 `arena-aiqi-metric` 能力的归档基线，汇总历次 OpenSpec 变更产出的 2 条需求及其验收场景（Scenario），作为后续变更的 MODIFIED / ADDED delta 的合并目标。
## Requirements
### Requirement: Weekly AIQI metric batch

系统 SHALL 于每周日 00:00 自动计算 AIQI 指标，公式 SHALL 为 `(1 - 检测成功率) × min(本周指认次数 / (活跃用户数 × 0.5), 1.0)`。检测成功率 SHALL 以本周成功指认次数占本周总指认次数的比例计算；本周指认次数 SHALL 取自图灵场指认事实源；活跃用户数 SHALL 取本周活跃侦探数。计算结果 SHALL 写入运营仪表盘数据源。

当猎手参与修正系数低于 0.3（样本不足）时，结果 SHALL 标注「样本不足」，SHALL NOT 作为可信指标对外使用。周报 SHALL 按周密钥幂等。同一份输入 SHALL NOT 重复计算。旧结果经核实后方可展示，迟到事件仅修正原周结果，不重新触发热身包。

#### Scenario: AIQI computed from weekly accusation ratios

- **WHEN** 周日跑批执行
- **THEN** 系统 SHALL 按公式产出当周 AIQI 并写入数据源
- **AND** 同一周 SHALL NOT 产生重复结果

#### Scenario: Insufficient sample is flagged

- **WHEN** 本周指认样本不足以支撑可信检测成功率
- **THEN** 结果 SHALL 标注「样本不足」
- **AND** SHALL NOT 被计入可信指标

#### Scenario: Publication precedes the first metric and a correction

- **WHEN** a source job is unpublished or still delivering, or the event count changes while publication is checked
- **THEN** the service MUST NOT publish intermediate counts. A later complete input SHALL correct the original result without creating a second row or granting a second pack.

### Requirement: Weekly net-flow report with inflation and warm-up alerts

系统 SHALL 于每周日 00:00（随 AIQI 一起）计算积分净流量周报：本周净流量 = 本周积分流入 - 流出。当净流量 > 0 时 SHALL 触发通胀预警；当净流量 < -15% 存量时 SHALL 触发热身包发放（向低余额用户发放积分）。周报 SHALL 按周密钥幂等。

#### Scenario: Positive net flow raises an inflation alert

- **WHEN** 本周积分净流量为正
- **THEN** 系统 SHALL 触发通胀预警记录

#### Scenario: Sharp net outflow triggers warm-up packs

- **WHEN** 本周净流量低于存量 -15%
- **THEN** 系统 SHALL 向低余额用户发放热身包积分
- **AND** 热身包发放 SHALL 记录流水并保持幂等

### Requirement: Apply warm-up packs to eligible balances

热身包发放 SHALL 在入账时复核低余额资格，流水只记录实际发放金额，不混入同时发生的奖励或扣款。

#### Scenario: A reward arrives just before the pack

- **WHEN** 低余额账户在热身包入账前已获得奖励且超过门槛
- **THEN** 不再发放，若全部候选人均已失去资格则本周记录显示未发放

#### Scenario: An eligible user spends points

- **WHEN** 候选人在发放前被扣款且仍符合低余额条件
- **THEN** 本次热身包流水仅记入规定额度，更新后余额包含该次扣款
