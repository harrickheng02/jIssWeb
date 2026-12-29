## Purpose

论坛帖子点赞、收藏、我的收藏与变更响应中的 `likeCount` / `likedByMe` / `favoritedByMe` 契约。
## Requirements
### Requirement: Like and favorite mutations are authenticated and idempotent

The system SHALL expose `POST` and `DELETE` under `/api/forum/posts/{postId}/like` and `/api/forum/posts/{postId}/favorite` for authenticated clients only. Duplicate `POST` for an existing relation SHALL NOT increase counters or return an error; duplicate `DELETE` when no relation exists SHALL succeed without error.

#### Scenario: Unauthenticated mutation rejected

- **WHEN** a client calls any like or favorite mutation without a valid Bearer token
- **THEN** the response SHALL be 401 with the unified error contract

#### Scenario: Missing post rejected

- **WHEN** an authenticated client calls a like or favorite mutation for a non-existent `postId`
- **THEN** the response SHALL be 404 with the unified error contract

### Requirement: Like count matches persisted likes

For each post, the persisted `likeCount` field SHALL equal the number of persisted like relations for that post after any successful like or unlike operation completes.

#### Scenario: First like increments count

- **WHEN** an authenticated user successfully creates a like relation for a post that had no prior like from that user
- **THEN** the post’s persisted `likeCount` SHALL increase by exactly one relative to its value immediately before the operation

#### Scenario: Unlike decrements count

- **WHEN** an authenticated user successfully removes an existing like relation
- **THEN** the post’s persisted `likeCount` SHALL decrease by exactly one relative to its value immediately before the operation
- **AND** `likeCount` SHALL NOT become negative

### Requirement: My favorites list endpoint

The system SHALL expose `GET /api/forum/me/favorites` for authenticated clients returning a paginated list of post summaries for posts the user has favorited, ordered by favorite creation time descending.

#### Scenario: Authenticated favorites list

- **WHEN** a client presents a valid Bearer token and requests `GET /api/forum/me/favorites` with supported pagination parameters
- **THEN** each item SHALL use the same summary field contract as the public posts list where applicable
- **AND** items SHALL only refer to posts that still exist and remain readable by the list contract

#### Scenario: Unauthenticated favorites list rejected

- **WHEN** a client without a valid token requests `GET /api/forum/me/favorites`
- **THEN** the response SHALL be 401

#### Scenario: Invalid pagination on favorites list

- **WHEN** a client sends invalid pagination parameters to `GET /api/forum/me/favorites`
- **THEN** the response SHALL use the unified error contract with a non-success HTTP status

### Requirement: Mutation responses return current engagement snapshot

Successful like, unlike, favorite, and unfavorite responses SHALL return a JSON body indicating the post id and current `likeCount` and booleans for whether the current user likes and favorites the post after the operation.

#### Scenario: Successful mutation response shape

- **WHEN** a like or favorite mutation completes with 2xx
- **THEN** the response body SHALL allow the client to read `likeCount`, `likedByMe`, and `favoritedByMe` for that post without an additional round trip

### Requirement: Favorites reflect public posts in collection order

收藏页 SHALL 仅返回当前用户收藏的公开帖子，按收藏时间及收藏记录编号倒序，按实际可见范围统计与分页。

#### Scenario: An inaccessible post was saved earlier

- **WHEN** 最新收藏的帖子已下架、待审、为草稿、不存在或尚未揭露
- **THEN** 其标题、摘要、作者和互动数据均不出现在收藏中，也不计入总数或占用页内位置
- **AND** 查看列表不删除收藏关系。帖子重新公开后按原收藏时间恢复。客户端不混入本机帖子，也不重新按发帖时间排序

#### Scenario: Only public posts accept interactions

- **WHEN** 请求对非公开或不存在的帖子提交或撤销点赞、收藏
- **THEN** 统一返回 404，不改变互动关系和计数。对公开帖的操作继续遵循登录与幂等约束

### Requirement: Act on a post and return to favorites

系统 SHALL 允许在公开帖详情和列表进行点赞及收藏，正确处理独立操作的并发、失败与会话切换。

#### Scenario: Add and remove a favorite

- **WHEN** 用户在详情收藏帖子，随后从个人中心取消收藏
- **THEN** 可看到最新收藏及收藏时间，取消成功后重新查找有效页。请求未完成或失败时不得提前移除条目，重复点击不产生重复操作

#### Scenario: Independent operations and sessions

- **WHEN** 点赞与收藏操作并行，或者操作中途离开页面或切换用户
- **THEN** 每个操作仅更新或恢复对应字段。新目标和新用户不受旧操作影响。未登录的访问者须先登录

#### Scenario: Competing writes or visibility change

- **WHEN** 同一帖子的互动交错完成，或关系写入期间帖子变为非公开
- **THEN** 较早的统计不得覆盖新计数。提交时重新核对公开状态，若已不可见，撤回本次关系变化并保留已有收藏时间
- **AND** 返回个人互动状态或本人待审内容的详情与回复接口禁止缓存

#### Scenario: A later recount also loses visibility

- **WHEN** two members change their own relations and the post becomes unavailable before either change is confirmed
- **THEN** both unsuccessful operations SHALL restore their respective original relations, identifiers and timestamps.

#### Scenario: A post disappears after its counter is saved

- **WHEN** a like or favorite counter is saved but the public snapshot is no longer available
- **THEN** a failed interaction SHALL restore its original relationship and reconcile the stored total with the remaining relationships.
