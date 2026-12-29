## ADDED Requirements

### Requirement: Follow a submission from the report dialog

用户 SHALL 能在举报后查看对应记录，在结果不明时核对已有提交。

#### Scenario: Successful or duplicate submission

- **WHEN** 用户提交服务端帖子或回复的举报
- **THEN** 成功后从对应位置提供查看进度入口。重复提交保留当前输入，允许查看原举报。网络异常、超时或服务端错误保留输入并允许在新标签中打开我的举报核对，不自动再次提交
- **AND** 旧账号或旧弹窗结果不会影响新目标。本机内容不提供虚假的服务端举报回执

### Requirement: Moderate the reviewed state

治理队列 SHALL 根据管理员实际看到的进度提交受理和状态修改，避免过时页面覆盖新进度。

#### Scenario: A second tab submits an outdated decision

- **WHEN** 一张工单在另一个页面被更新，当前管理员仍按旧状态处理
- **THEN** 提示工单已变更并按当前筛选重新读取，保留仍可见的展开项。不得自动重发决定。确认最新状态后仍允许主动修改
- **AND** 同一工单写入期间不接受重复决定。离开页面或切换账号后不应用旧请求结果

#### Scenario: A moderator loses board or session access while exporting

- **WHEN** the page is disposed, the session changes, or the role or board grant changes while a request is outstanding
- **THEN** the previous response MUST NOT trigger a download, expose a preview or alter the new queue. The current authorized scope SHALL be fetched again when applicable.

#### Scenario: Moderation access changes while reading a reported post

- **WHEN** a token renewal changes the role or board permissions while the post detail is open
- **THEN** the page SHALL discard loaded and pending content from the old access scope and fetch the post and replies with current permissions. Reordering the same boards SHALL preserve the editor.
