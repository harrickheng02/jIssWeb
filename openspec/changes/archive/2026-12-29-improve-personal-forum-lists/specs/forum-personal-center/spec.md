## ADDED Requirements

### Requirement: Filter and reopen authored content

系统 SHALL 仅从当前登录者自己的已发布与待审帖子、回复中筛选，按创建时间与编号倒序分页。列表的状态与页码可恢复。

#### Scenario: Only my pending content

- **WHEN** 用户选择审核中或已发布
- **THEN** 服务端在计数与分页前筛选本人对应状态。草稿、已删除内容和待揭露内容不进入结果。返回全部时兼容原有列表
- **AND** 客户端不得指定他人身份，接口拒绝不明确的状态和越界分页参数，响应不缓存

#### Scenario: Locate the original reply

- **WHEN** 用户查看我的回复
- **THEN** 审核中的回复有明确标记。可访问原帖时显示标题并提供指向对应楼层的链接，进入详情后能定位该回复
- **AND** 未揭露父帖的回复不进入列表和总数。其他原帖无法访问时只保留本人的回复，避免展示原帖标题或无效跳转

#### Scenario: Page changes and local items

- **WHEN** 用户切换筛选、返回、刷新或最后一页记录消失
- **THEN** 切换筛选重置首页。返回时可恢复页码，越界时回到有效页。加载失败显示可重试的错误
- **AND** 本人本机帖子和回复仅合入各自全部列表首页，不影响服务端分页和收藏。过期结果不能覆盖新筛选或新会话
