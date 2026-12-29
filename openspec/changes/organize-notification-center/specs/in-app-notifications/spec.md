## ADDED Requirements

### Requirement: Read only the chosen notifications

系统 SHALL 只在用户打开单条通知、手动标记或明确选择批量已读时更新已读状态。普通离页和切换身份不得批量处理。

#### Scenario: Opening one notification

- **WHEN** 用户打开含有帖子或回复链接的通知
- **THEN** 仅尝试标记这一条，仍能进入对应内容。写入失败不伪造已读状态，不阻断正常导航
- **AND** 进入收到的质询、改变筛选或离开页面不自动标记其他通知

#### Scenario: Reading a specific category

- **WHEN** 用户对一个具体分类选择全部已读
- **THEN** 仅将当前账号该分类各页中已放行且未读的提醒设为已读，重试保留首次已读时间
- **AND** 未知分类或把全部传给分类端点必须拒绝，原有全部已读操作仍支持明确处理各分类

### Requirement: Notify a post author once when a pending reply becomes public

系统 SHALL 在待审回复获准公开后向公开原帖的作者提供与普通公开回复一致的提醒，含可定位的回复编号。

#### Scenario: Approval and resumption

- **WHEN** 他人的待审回复成为公开内容，或在处理该审批时恢复未完成的决定
- **THEN** 仅投递一次，按通知实际发出时间排序。重复审核不改变通知编号、时间、已读状态或评论数

#### Scenario: No actionable reply

- **WHEN** 回复仍待审、被驳回、来自帖子作者本人、只是再次批准已公开内容，或原帖不公开
- **THEN** 不新增回复通知
