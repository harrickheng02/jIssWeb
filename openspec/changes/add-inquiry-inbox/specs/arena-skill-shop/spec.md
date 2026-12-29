## ADDED Requirements

### Requirement: An inquiry has a full response window after publication

公开质询 SHALL 从首次公开起给予收件人 24 小时回应期。已开始的回应期不得因重试、复审、查看通知或访问详情而延长。

#### Scenario: First approval after a long review

- **WHEN** 新质询曾等待审核超过一天，现首次通过
- **THEN** 公开后仍有完整的 24 小时回应期，审核前不可见且不参与优先调度
- **AND** 处于有效期的质询即使早于普通热帖的日期范围，仍在原有时段、开关和额度内参与优先调度

#### Scenario: Interrupted publication

- **WHEN** 审核决定已保存，写入公开状态之前或之后发生中断
- **THEN** 恢复审批时从帖子首次公开时计时。公开后已按时提交且可见的本人回复仍可计入，不能因任务稍后才生效而漏记
- **AND** 无等待标记的历史任务沿用原期限。直接公开的问题也不扣除自动审核所用时间

#### Scenario: A response is reviewed or submitted late

- **WHEN** 收件人在截止前提交回复，审核完成时已超过截止时间
- **THEN** 回复公开后记为已回应，待审或被拒绝时不能算作已回应。到期后可在历史和原帖看到按时提交仍待审的提示
- **AND** 截止时刻及之后提交的普通讨论、第三方发言及本机草稿不能完成该质询

#### Scenario: Concurrent notification polling

- **WHEN** a recipient answers a public inquiry before its pending task is activated and polls during approval recovery
- **THEN** the valid reply SHALL count within the original window even if notification delivery was already acknowledged. Polling SHALL wait for reply reconciliation.

### Requirement: Recipients can revisit their own inquiries

系统 SHALL 为已登录收件人提供单独的质询列表。列表及回应状态仅本人可见，私人响应不得缓存。

#### Scenario: Choosing a question

- **WHEN** 收件人查看进行中的质询
- **THEN** 最近截止的问题排在前面，展示公开问题摘要和回应期限，并区分可回复、本人回复待审和回复锁定
- **AND** 仅有效且可回应的问题可直达回复框。到达原帖后重新核实状态，不替用户提交回复

#### Scenario: Checking the outcome and loading older questions

- **WHEN** 本人切换到已回应或已到期，或在同一分类继续加载
- **THEN** 历史按截止时间从新到旧展示，相同截止时间也能稳定翻页。网络错误时保留现有列表和游标，支持重试
- **AND** 页面到期后不再催促回应。分类或登录身份改变后，旧响应不能覆盖当前列表

#### Scenario: A page boundary is no longer visible

- **WHEN** 继续加载时上一页的末条原帖已被隐藏
- **THEN** 返回与无效游标相同的错误。客户端撤下旧页，从原分类首页自动恢复一次，不反复请求失效游标

#### Scenario: Restricting private information

- **WHEN** 游客、其他用户或管理员尝试查询，或原帖不再公开
- **THEN** 未登录须拒绝。已登录也只能查询本人收到的公开质询，隐藏、待审、未揭露、已删除和缺失的原帖不得展示或占用分页名额
- **AND** 不返回使用对象、内部标识、审核信息或待审回复的正文
