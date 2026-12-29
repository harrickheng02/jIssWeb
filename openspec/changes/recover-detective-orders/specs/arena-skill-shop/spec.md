## ADDED Requirements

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
