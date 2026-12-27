## ADDED Requirements

### Requirement: Independent dashboard refresh and period query

仪表盘 SHALL 允许用户选择每 60 秒刷新聚合，默认关闭。聚合的刷新和临时服务故障 MUST NOT 重置管理员自选日期和已有统计。

#### Scenario: Administrator sees an aggregation error

- **WHEN** 运营聚合出现网络或服务故障
- **THEN** 管理员 SHALL 仍可查询日期统计，重试聚合不得清空已有结果或自动重查区间

#### Scenario: Permission is denied

- **WHEN** 用户不是管理员，或运营接口明确拒绝登录或授权
- **THEN** 界面 MUST NOT 保留区间统计入口和结果，拒绝后仅当聚合成功且仍是管理员时可恢复入口

#### Scenario: Optional refresh is enabled

- **WHEN** 选择自动刷新
- **THEN** 页面 SHALL 仅在可见且无在途聚合请求时每分钟加载聚合。手动操作不得造成并发请求，关闭选项或卸载页面时 SHALL 停止轮询
