## MODIFIED Requirements

### Requirement: 游戏进展面板数据

游戏进展面板 SHALL 只返回本周指认总次数 `weeklyAccusations`、下次揭露时间 `nextRevealAtUtc` 与传说级猎物总数 `legendaryPreyCount`。每周按上海时间周一开始，重复参与的同一人可贡献多次有效指认。传说级猎物仅统计当前具备该标记的账号。服务 MUST NOT 在该面板按指认人分组、选取个人排名、加载目标清单或返回个人信息。运营接口 SHALL 禁止响应缓存。

#### Scenario: 揭露倒计时计算
- **WHEN** 按默认调度配置计算任意时刻的下一次揭露时间
- **THEN** `nextRevealAtUtc` 为下一个周五 22:00（Asia/Shanghai）且跨周/跨月边界正确

#### Scenario: Aggregate game progress for authorized operators

- **WHEN** 版主或管理员读取存在本周指认、往周指认和传说级猎物的仪表盘
- **THEN** 游戏进展 SHALL 只含三个汇总字段，不包含原始账号、代号、个人名次、个人次数或逐个猎物的记录
- **AND** 非授权访问 SHALL 仍然被拒绝

#### Scenario: New client reads the earlier dashboard version

- **WHEN** 旧响应仍带有个人排名或猎物列表
- **THEN** 客户端 SHALL 丢弃名单，不展示列表、单项次数或从列表猜测缺失的汇总数
