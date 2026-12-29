# forum-personal-center Specification

## Purpose
TBD - created by archiving change m2-forum-personal-center-minimal. Update Purpose after archive.
## Requirements
### Requirement: Authenticated personal center hub route

The SPA SHALL expose at least one authenticated route (for example `/me`) that acts as a personal center hub from which the user can navigate to my posts, my replies, my favorites, profile (or equivalent profile maintenance), and a settings or placeholder section.

#### Scenario: Guest redirected from personal center

- **WHEN** a user without a valid session navigates to the personal center hub route
- **THEN** the application SHALL apply the same authentication guard behavior as other `requiresAuth` routes (for example redirect to auth)

#### Scenario: Authenticated user sees hub navigation

- **WHEN** a logged-in user opens the personal center hub
- **THEN** the UI SHALL present navigation affordances to my posts, my replies, my favorites, and profile or settings areas described in this capability

### Requirement: My posts list experience

The personal center SHALL include a view that loads the current user's posts using the authenticated forum API (`GET /api/forum/me/posts` or documented equivalent), with pagination, loading state, empty state when the user has no posts, and a distinct error state when the request fails.

#### Scenario: My posts uses server-side identity only

- **WHEN** the my posts view loads data
- **THEN** the client SHALL NOT rely on a client-supplied user identifier to choose the owner filter beyond what the backend derives from the Bearer token per `openspec/specs/token-identity-consistency`

#### Scenario: My posts empty state

- **WHEN** the my posts API returns success with zero items for the user
- **THEN** the UI SHALL show an empty state distinct from loading and error states

### Requirement: My replies list experience

The personal center SHALL include a view that loads the current user's replies using the authenticated forum API (`GET /api/forum/me/replies` or documented equivalent), with pagination, loading state, empty state, and error state distinct from empty.

#### Scenario: Reply links to originating post when identifiers exist

- **WHEN** a reply list item includes a post identifier suitable for deep linking
- **THEN** the UI SHALL provide navigation to that post's detail view

### Requirement: My favorites list experience

The personal center SHALL include a view that loads the current user's favorited posts using `GET /api/forum/me/favorites` (or the documented equivalent path under `openspec/specs/forum-post-like-favorite`), with pagination, loading state, empty state, and error state distinct from empty.

#### Scenario: Favorites list item contract

- **WHEN** the favorites list returns items for display
- **THEN** each item SHALL use the same post summary field contract as the public posts list where applicable, or a documented field mapping demonstrable in review

#### Scenario: Unauthenticated favorites view

- **WHEN** a session expires while viewing my favorites and a refetch occurs without a valid token
- **THEN** the application SHALL surface failure consistent with other authenticated forum calls (for example 401 handling or redirect to auth)

### Requirement: Profile integration from personal center

The personal center SHALL provide a clear path for the user to open the existing profile maintenance experience (same routes and APIs as today, for example `/profile` with `getProfile` / `updateProfile`), without introducing a second conflicting profile editor unless explicitly documented.

#### Scenario: Navigate to profile from hub

- **WHEN** the user selects profile from the personal center navigation
- **THEN** the application SHALL navigate to the established profile route or render the same profile editor component used elsewhere

### Requirement: Settings or placeholder section

The personal center SHALL expose a settings area or tab that includes at minimum a demonstrable sign-out path consistent with the rest of the app, and either a user-visible theme control if the shell already supports theme switching, or an explicit placeholder indicating deferred settings, plus distinguishable empty or failure messaging where applicable.

#### Scenario: Sign-out reachable from personal center

- **WHEN** an authenticated user opens the settings or hub area
- **THEN** they SHALL be able to trigger logout through an affordance documented in tasks (reusing existing auth store or header logout behavior)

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

### Requirement: My reports list and progress

个人中心 SHALL 提供我的举报入口，分别展示本人不同阶段的举报，支持直接进入特定记录和返回原列表。

#### Scenario: Review my submissions

- **WHEN** 用户进入我的举报并切换筛选、翻页或刷新
- **THEN** 展示各阶段数量、举报类型、提交时间与当前状态。切换筛选回到第一页，末页收缩后回到有效页，后退恢复原筛选和页码
- **AND** 区分空结果、无效地址与加载失败，支持重试。切换账号或页面后旧结果不得覆盖当前视图

#### Scenario: Inspect one report

- **WHEN** 从列表、提交回执或通知进入单条记录
- **THEN** 可查看提交说明、已发生的处理节点和最新状态。公开的回复可直接定位到楼层。不可用的原内容不提供入口
- **AND** 编号已不可用时显示统一提示并允许返回列表，不显示上一次记录或内部错误

### Requirement: Detective season history

The authenticated personal center and points page SHALL link to the season view. A player SHALL be able to switch between monthly and quarterly standings, jump directly to a month, revisit past periods, inspect each elapsed month in a quarter and return to the current period. The view SHALL explain UTC boundaries, scoring, anonymous ties and the distinction between spendable balance and season score.

#### Scenario: Revisit a closed month

- **WHEN** the user opens a month from a historical quarter and reloads the page
- **THEN** the same month SHALL be shown, with a route back to its quarter and the current season

#### Scenario: Month boundary

- **WHEN** the user keeps the live monthly view open across a UTC rollover
- **THEN** the view SHALL reload the new month without advancing an explicitly selected historical period

#### Scenario: Quarter boundary

- **WHEN** the latest quarter changes and the player has no new scoring transactions
- **THEN** the latest view SHALL show zero points with no rank, while a link to the previous quarter SHALL retain its original results

#### Scenario: Delayed response

- **WHEN** a user changes period or signs out before a request completes
- **THEN** the previous response MUST NOT overwrite the new selection or reveal the previous account's results

#### Scenario: No activity or temporary outage

- **WHEN** a request fails, nobody has participated or the caller has not participated
- **THEN** the view SHALL distinguish the three states and offer retry for failure
