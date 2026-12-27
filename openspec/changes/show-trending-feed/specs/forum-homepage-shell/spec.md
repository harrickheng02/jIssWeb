## ADDED Requirements

### Requirement: Trend selection in the home feed

首页 SHALL 提供独立的趋势筛选。趋势与热门、精华列表 SHALL 保持服务端顺序。关键词搜索仍以搜索顺序为准。右侧热门列表 SHALL 继续使用相同板块的 hot 排序。

#### Scenario: Switch to trending from a later page

- **WHEN** 用户在普通帖子列表第 2 页切换到趋势
- **THEN** 客户端请求第 1 页，传递 sort=trending 并保留板块和标签，按响应顺序展示卡片

#### Scenario: Older requests complete last

- **WHEN** 较早的请求在最新筛选后返回或失败
- **THEN** 旧请求不得覆盖当前列表、计数、错误或加载状态，首屏板块和公告仍可用

#### Scenario: Board changes or signed-in users

- **WHEN** a signed-in user changes boards or pages while a previous board is loading
- **THEN** the sidebar SHALL retain only the selected board's response and the latest list SHALL keep sticky posts first and include local posts only on its first page
