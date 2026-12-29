## MODIFIED Requirements

### Requirement: Silent accusation endpoint with a uniform response

Model 服务 SHALL 提供 `POST /api/arena/accusations`，请求体含 `targetUserId`，仅对已登录用户开放。指认记录 SHALL 仅对系统可见，不向任何用户（含指认者本人、被指认方、版主、运营账号）公开。

所有业务分支 SHALL 返回**字节级一致**的成功响应（含响应头）：`200 {code:0,message:"ok",data:{}}`。业务分支至少包括：首次指认成功、7 天内重复指认、目标不存在、目标不可指认、参数校验失败、限流命中、鉴权失败、内部异常。系统 SHALL NOT 通过状态码、响应体字段、响应头、耗时或错误信息区分这些分支。

系统 SHALL NOT 提供指认记录的查询端点（GET）、「我的指认」列表、按目标或按单条指认的结果查询、提交结果反馈、待揭露数量、红点、倒计时或任何等价能力。

图灵场周报 SHALL 仅在归属周已结束、结算已公布且投递完成后允许人类账号查看本人的当周命中与误判总次数。周报 MUST NOT 暴露指认记录、指认与帖子的关联、判定时间或目标信息。周报的个人结果 MUST NOT 接受账号、目标、起止时间或其他子集筛选。该汇总不修改原有的奖励通知规则，误判 SHALL NOT 触发通知。

#### Scenario: First accusation is recorded privately

- **WHEN** 已登录用户提交合法的 `targetUserId`
- **THEN** 系统 SHALL 私下记录一次待处理指认，对同一指认人和目标启用七天去重
- **AND** SHALL 以并发安全的方式将对应目标的本周统计增加一次
- **AND** SHALL 返回统一成功响应，不暴露目标身份、判定结果或记录条数

#### Scenario: Duplicate and invalid branches are indistinguishable

- **WHEN** 请求命中 7 天重复、目标不存在、参数错误、限流或内部异常中的任意一种
- **THEN** 系统 SHALL 返回与首次成功指认字节级一致的 `200` 响应
- **AND** SHALL NOT 在响应体、响应头、日志或审计 feed 中留下可区分的业务分支痕迹

#### Scenario: Personal weekly aggregate after publication

- **WHEN** 一名人类用户在当周结算完全公布后查看本人战绩
- **THEN** 周报 SHALL 只按已验证的本人和完整周返回判定的汇总，其他账号即使为运营者也无法代查
- **AND** 该周未结算的指认和被指认的普通用户 SHALL NOT 在周报中留下可查询的记录
