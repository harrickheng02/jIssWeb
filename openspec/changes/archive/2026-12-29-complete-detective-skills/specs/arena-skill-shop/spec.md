## ADDED Requirements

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
