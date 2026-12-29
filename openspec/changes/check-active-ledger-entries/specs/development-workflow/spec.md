## ADDED Requirements

### Requirement: Active changes are registered in the current work section

每个活动变更的完整目录名 MUST 出现在至少一份模块账本的二级“进行中”章节。校验器 SHALL 忽略围栏代码示例，并在漏登时报告变更名。

#### Scenario: Only historical or partial matches

- **WHEN** 完整名称只出现在当前状态、已交付、更新记录或围栏示例中，进行中仅有更长的相似变更名
- **THEN** 工作流校验失败并指出漏登的变更

#### Scenario: One module owns the registration

- **WHEN** 一个模块在进行中子标题下以链接或行内代码登记了完整变更名
- **THEN** 无需其他模块重复登记即可通过覆盖检查
