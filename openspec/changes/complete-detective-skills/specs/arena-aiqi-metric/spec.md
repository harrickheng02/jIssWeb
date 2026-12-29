## ADDED Requirements

### Requirement: Apply warm-up packs to eligible balances

热身包发放 SHALL 在入账时复核低余额资格，流水只记录实际发放金额，不混入同时发生的奖励或扣款。

#### Scenario: A reward arrives just before the pack

- **WHEN** 低余额账户在热身包入账前已获得奖励且超过门槛
- **THEN** 不再发放，若全部候选人均已失去资格则本周记录显示未发放

#### Scenario: An eligible user spends points

- **WHEN** 候选人在发放前被扣款且仍符合低余额条件
- **THEN** 本次热身包流水仅记入规定额度，更新后余额包含该次扣款
