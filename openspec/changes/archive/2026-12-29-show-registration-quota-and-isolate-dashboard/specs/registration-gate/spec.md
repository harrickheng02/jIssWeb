## ADDED Requirements

### Requirement: Registration page reports known global quota

注册页 SHALL 按匿名状态显示全站注册余量。未知状态 MUST NOT 视为不限或名额耗尽。实际注册结果仍由服务端决定。

#### Scenario: Positive or unlimited quota

- **WHEN** 注册开放并且接口返回正整数或 -1
- **THEN** 注册页 SHALL 分别显示当日全站剩余名额或不限，不得用名额提示遮盖具体提交错误

#### Scenario: Closed, exhausted or unavailable

- **WHEN** 注册关闭、全站名额用尽或尚未取得有效状态
- **THEN** 关闭或用尽时页面 SHALL 分别提示原因并禁用提交，未知时 MUST NOT 显示虚构的余量
