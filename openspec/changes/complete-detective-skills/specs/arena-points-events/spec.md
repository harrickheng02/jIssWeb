## ADDED Requirements

### Requirement: Settle points from the producer's stored event

账务侧 SHALL 直接读取揭露服务的原始时间和变动值，按原有规则消费。重放 MUST NOT 重复计入。积分页 SHALL 分页展示本人的收支、变动后余额与时间，购买和月度衰减使用可读名称。

#### Scenario: Read a reveal event and buy a skill

- **WHEN** 数据库中存在带 OccurredAt 的成功指认结算事件
- **THEN** 入账后的积分可用于购买技能，流水时间反映原事件，不包含目标或事件编号

#### Scenario: A purchase finishes while monthly decay is running

- **WHEN** 月度任务已选中账户，购买或入账在衰减扣款前完成
- **THEN** 衰减 SHALL 按操作时的实际余额计算并记账，不得覆盖并发扣款或入账，余额已归零时不追加衰减流水

#### Scenario: Retry an interrupted settlement

- **WHEN** 一笔结算已领取，余额、流水、护盾核销或完成标记写入时发生中断
- **THEN** 重试 SHALL 仅补全未完成的步骤，保留当时的实际变动和结算后余额，不重复增减积分或核销第二份护盾
- **AND** 并发消费者不得跳过尚未完成的事件，旧版的完成记录仍然有效

#### Scenario: An older event ID arrives late

- **WHEN** a smaller event ID is committed after the cursor advances
- **THEN** the consumer SHALL check earlier receipts, finish any pending batch first and apply the unprocessed event once. Previously completed receipts remain final.
