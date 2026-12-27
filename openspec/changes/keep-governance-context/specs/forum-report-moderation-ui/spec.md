## ADDED Requirements

### Requirement: Report queue keeps a valid page after moderation

举报队列 SHALL 在结果集收缩后保留有效页码和筛选条件。队列中处理内容删除时 SHALL 留在队列并刷新。

#### Scenario: Last item leaves the last page

- **WHEN** 当前页超过仍有数据的最后一页，服务端未自动修正页码
- **THEN** 客户端 SHALL 查询最后一个有效页一次，不得用越界空页替换仍有结果的列表

#### Scenario: Empty queue or corrected response

- **WHEN** 服务端确认总数为零，或已经返回修正后的有效页
- **THEN** 客户端 SHALL 复位到第一页或接收已修正的页码，不得重复查询

#### Scenario: New filter supersedes page correction

- **WHEN** 补查仍在进行，用户切换筛选
- **THEN** 旧结果 MUST NOT 改变新筛选的当前页、列表、总数、错误或加载状态

#### Scenario: A moderator deletes the post from an expanded report

- **WHEN** 版主在当前展开举报中删除帖子成功
- **THEN** 队列 SHALL 刷新列表并保留治理工作区，MUST NOT 将版主送回首页
