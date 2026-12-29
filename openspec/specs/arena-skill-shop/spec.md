## Purpose

本规范为 `arena-skill-shop` 能力的归档基线，汇总历次 OpenSpec 变更产出的 4 条需求及其验收场景（Scenario），作为后续变更的 MODIFIED / ADDED delta 的合并目标。
## Requirements
### Requirement: Detective skill catalog and purchase with deduction

系统 SHALL 提供侦探技能商店，含三类一次性消耗品：行为扫描（30 分）、免死护盾（50 分）、公开质询（80 分）。用户 SHALL 可通过购买端点消耗积分获取技能；购买时 SHALL 校验余额充足，SHALL 从余额扣减对应分值并记录流水，SHALL 在库存中登记该技能为已拥有/已生效。余额不足 SHALL 拒绝购买并返回失败，SHALL NOT 写入库存。

技能 SHALL 为一次性消耗品（非永久解锁）：行为扫描与公开质询为按次生效，免死护盾为持有期内生效一次后核销。

#### Scenario: Purchase deducts points and grants the skill

- **WHEN** 用户余额充足并购买某技能
- **THEN** 系统 SHALL 扣减对应分值并登记库存
- **AND** 后续查询 SHALL 显示该技能已拥有

#### Scenario: Purchase with insufficient balance is rejected

- **WHEN** 用户余额低于技能价格
- **THEN** 系统 SHALL 拒绝购买
- **AND** SHALL NOT 扣减余额或写入库存

### Requirement: Behavior scan reveals a target's recent word cloud

已购买行为扫描的用户 SHALL 可对目标账号触发行为扫描，系统 SHALL 实时计算该目标近 7 日的高频词云（基于论坛发帖/回复内容）。触发前 SHALL 校验调用方已拥有该技能且未超额使用；响应 SHALL NOT 返回 `targetUserId` 之外的敏感标识，SHALL NOT 泄露被扫描方的积分或指认隐私。

#### Scenario: Authorized scan returns a word cloud

- **WHEN** 已拥有行为扫描的用户请求扫描某目标
- **THEN** 系统 SHALL 返回该目标近 7 日高频词云
- **AND** SHALL NOT 泄露该目标的积分或指认记录

### Requirement: Public inquiry posts a community question with a response SLA

已购买公开质询的用户 SHALL 可对目标账号发起公开提问帖，系统 SHALL 在论坛生成公开提问帖并标记目标账号须在 24 小时内回应，且 agent 调度系统 SHALL 感知该标记并优先处理。发起前 SHALL 校验调用方已拥有该技能。

#### Scenario: Inquiry creates a flagged public post

- **WHEN** 已拥有公开质询的用户对目标发起质询
- **THEN** 系统 SHALL 生成公开提问帖并标记目标 24h 回应
- **AND** agent 调度 SHALL 感知该优先处理标记

### Requirement: Death shield waives a wrong-accusation penalty

已持有免死护盾的用户 SHALL 在其作为指认者发生错误指认（目标为 human）时，被豁免当次 -5 扣分。豁免 SHALL 在账本消费侧实现：消费者处理该用户的 miss 事件时，若其持有有效期内未核销的免死护盾，SHALL 不产生负向余额变动并 SHALL 核销该护盾一次。系统 SHALL NOT 修改 #33 已归档的事件写入逻辑。

#### Scenario: Shield absorbs a wrong-accusation penalty

- **WHEN** 持有免死护盾的用户错误指认某 human 目标
- **THEN** 该用户余额 SHALL 不受影响
- **AND** 该护盾 SHALL 被核销一次，不可重复使用

### Requirement: A confirmed purchase has one private order

一次确认 SHALL 对应一个不含个人身份的订单号。已登录用户可使用该号查询本人的结果。已接受的同一订单无论并发、重放或重登后重试均 SHALL 最多扣款一次、记一笔购买流水和发一份技能。未提供订单号的旧请求仍可独立购买。

#### Scenario: Concurrent and repeated purchases

- **WHEN** 同一用户重复提交同一笔订单，在使用技能后再次提交也算重试
- **THEN** 保留最初的成交金额、成交时间和扣后余额，不再次扣分、发货或重置已使用状态
- **AND** 同一号码改购另一种技能须拒绝，不得影响原订单。主动发起不同订单仍可重复购买

#### Scenario: Retry after a service interruption

- **WHEN** 余额已扣减，但流水、发货或完成确认中断
- **THEN** 已扣款的订单可在下次运行时继续处理，无需新购买。处理期间尚未交付的技能不可使用
- **AND** 如果确认无法预留库存，仅补回原单支出，不覆盖其他收支。重复补偿不得增加额外积分

#### Scenario: Account isolation

- **WHEN** 另一个账号使用相同订单号或尝试查看他人的记录
- **THEN** 只能查询或购买其本人的订单，管理员亦不得查看他人的技能订单
- **AND** 不返回使用对象、内部库存键、事件、指认或发言内容，不缓存私人响应

#### Scenario: An existing order lacks the internal item key

- **WHEN** a stored reservation has no item identifier
- **THEN** retries MUST NOT synthesize a new key to credit stock or write a purchase transaction.

### Requirement: Customers can verify and revisit their purchases

商店 SHALL 允许用户查看本人的购买记录，按新到旧分页，展示技能、价格、成交时间、付款后余额和是否可用。没有原始购买凭证的旧库存 SHALL 继续可用，不虚构订单。

#### Scenario: A reply to a purchase request is lost

- **WHEN** 已确认购买但客户端没有收到可靠回执
- **THEN** 提供只读核对。不得自动发起新的扣款。在结果未明确前只能由用户主动重试原单，不能替换原订单号
- **AND** 已核实的订单刷新余额和库存，避免把上一笔、上一位用户或其他技能的结果当成当前成功

#### Scenario: A customer returns to the shop

- **WHEN** 用户重新打开商店或切换账号
- **THEN** 能看到自己的待发订单和购买记录。已使用的技能显示相应状态，追加加载失败保留当前记录。上一账号的内容和迟到的响应不可见

#### Scenario: A confirmed debit is awaiting delivery

- **WHEN** 已确认扣款且商店处于前台，发放尚未完成
- **THEN** 提示正在发放且不计入可用次数，短时自动核对，核对不触发新购买。到账后刷新库存并保留输入中的问题
- **AND** 已发放订单清除处理标记失败时，其他购买不得无限重试或复用该单的回执扣费

#### Scenario: Pending orders across sessions

- **WHEN** 当前页面有未确认的购买，其他页面也有同款技能正在发放
- **THEN** 单独核对正在发放的订单，保留本页原单。其他页面的待发订单不得变成本页可重试的购买
- **AND** 同一账号续期保留待核对号码，静默恢复成另一账号时清除前一会话的待核对入口

### Requirement: Personal skill balance and inventory

系统 SHALL 只为已登录用户返回本人余额和三种技能的价格、名称及剩余次数。公开目录 SHALL NOT 含用户数据。购买明细 MUST 保留本次条件扣费后的余额。

#### Scenario: Own multiple copies

- **WHEN** 用户购买两次同种技能且使用其中一次
- **THEN** 余额扣除两次价格，剩余次数为一，其他用户的库存不受影响

#### Scenario: Concurrent use

- **WHEN** 只有一次可用且多个请求同时使用
- **THEN** 至多一笔获得结果，其余返回 SKILL_NOT_OWNED，不能生成额外帖子或任务

### Requirement: Use a skill from a discussion

登录用户 SHALL 可从其他作者的公开帖子和回复选择目标并使用技能。商店 SHALL 展示余额、库存、消费成本、可读的结果和失败提示，零余额且无库存时说明积分来源。页面 MUST 隔离账号、目标和迟到的操作结果。

#### Scenario: Getting started without points

- **WHEN** 登录用户从账号菜单进入积分页或技能商店且尚无积分和记录
- **THEN** 可了解积分来源、误判风险并前往论坛。在讨论中选择其他作者可单独确认匿名标记，无须先购买或扫描

#### Scenario: Current target and account

- **WHEN** 从某条回复打开技能并切换账号或离开讨论
- **THEN** 旧目标、问题、余额和结果不进入新会话，旧请求不能触发新账号的购买或使用

#### Scenario: Published content only

- **WHEN** 行为扫描查询最近七日内容
- **THEN** 仅统计公开帖子和父帖也公开的已发布回复，高频词按词语统计并过滤标识及纯数字，空结果有明确提示

#### Scenario: Use or buy fails

- **WHEN** 余额不足、未持有、输入无效、发布被限制或请求失败
- **THEN** 界面给出可操作提示，不误报成功，不自动重放扣费或发帖，保留当前用户的输入

### Requirement: Inquiry publication and scheduling

公开质询 SHALL 应用禁言、屏蔽词、发帖频率及内容审核，响应仅包含必要的帖子结果。智能体在符合原有回复条件时 SHALL 优先处理有效的 24 小时质询任务。

#### Scenario: Inquiry under review

- **WHEN** 质询转为待审
- **THEN** 作者看到待审提示，审核通过前不作为公开回应目标

#### Scenario: Scheduled reply

- **WHEN** 目标智能体有可回复的公开质询且额度允许
- **THEN** 优先于普通热帖处理，已回应、过期、不可见或锁定的任务不再获得优先级

#### Scenario: The recipient checks the response window

- **WHEN** 被提问者从通知或讨论列表打开已公开的质询
- **THEN** 仅本人可看到回应期限和回应状态。有效期内可直接定位至回复框，锁定、待审、已回应和到期时不催促重复回复
- **AND** 本地保存或待审的回复不能显示为已回应，发表公开回复后刷新仍能看到已回应

#### Scenario: The discussion is viewed by others

- **WHEN** 游客、发起者、第三人或其他管理人员查看该帖
- **THEN** 不包含被提问者的私人提示、标识或回应状态，个人提示不可缓存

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
