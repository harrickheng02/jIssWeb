# m2-in-app-notifications-minimal Specification

## Purpose
TBD - created by archiving change m2-in-app-notifications-minimal. Update Purpose after archive.
## Requirements
### Requirement: Notification list item deep link contract
The system SHALL return each notification list item with deep link fields sufficient to navigate to the related forum content.

#### Scenario: Reply-to-post notification links to post and reply
- **WHEN** the system returns a notification created from a reply-to-post event
- **THEN** the item SHALL include `PostId`
- **AND** the item SHALL include `ReplyId`

#### Scenario: Notification list item has renderable summary
- **WHEN** the system returns a notification list item
- **THEN** the item SHALL include a human-readable summary payload sufficient for UI rendering, including `PostTitle` and the actor's identity reference (`ActorSubId` or equivalent)

### Requirement: Notification list supports unread-only filter
The system SHALL allow the caller to request only unread notifications in the notification list endpoint.

#### Scenario: Unread-only list
- **WHEN** the caller requests the notification list with an unread-only parameter
- **THEN** the response SHALL include only notifications that are unread (`ReadAtUtc` is null or equivalent)

### Requirement: Notification unread count endpoint
The system SHALL expose an authenticated endpoint that returns the unread notification count for the current user.

#### Scenario: Unread count reflects unread rows
- **WHEN** an authenticated caller requests the unread notification count
- **THEN** the response SHALL equal the number of notifications for the caller where read state is unread

### Requirement: Reply notification write is idempotent per reply id
The system SHALL prevent duplicate reply-to-post notifications from being persisted for the same reply event.

#### Scenario: Duplicate write attempt
- **WHEN** the system attempts to persist a second reply-to-post notification for the same `ReplyId`
- **THEN** the system SHALL store at most one notification for that `ReplyId`

### Requirement: Filter notifications and show unread counts by category

通知列表 SHALL 支持全部、回复、质询、奖励与系统分类。各分类未读数限当前账号和已放行记录，保持与页头总数一致。

#### Scenario: Combined filters

- **WHEN** 用户按分类和只看未读筛选并翻页
- **THEN** 先筛选再按创建时间和编号倒序分页，只展示选定范围的结果。各分类未读总数不受页码、分类和未读筛选限制
- **AND** 未指定分类时保留全部列表。无效分类须拒绝。未放行奖励不会出现在任何计数或分类中

#### Scenario: An invalid or ambiguous category

- **WHEN** 通知页或列表接口收到未知、空值或多个分类，或旧服务未返回对应分类计数
- **THEN** 列表接口拒绝不明确的分类。通知页提示重新选择或重试，不将混合列表当作具体分类，也不退回全部已读。用户可主动选择全部查看旧版列表

#### Scenario: Remaining on a useful page

- **WHEN** 最后一页的未读记录被读完，或用户刷新页面、切换筛选
- **THEN** 重新核对结果和有效页码，可恢复当前选择。加载失败可重试，不显示为无消息
- **AND** 旧查询或旧身份的结果不能覆盖当前列表和页头未读数

#### Scenario: Manual refresh and background polling

- **WHEN** 用户手动刷新通知或重试成功，服务器返回各分类未读数
- **THEN** 直接采用返回的全部未读数更新页头，无需等待下一轮轮询。分类列表与轮询同时进行时，页头采用同一会话中请求发起顺序最新的成功结果

#### Scenario: The read receipt arrives after returning to the list

- **WHEN** 用户打开原帖后在已读回执到达前返回通知页，或使用新标签页打开原帖而保留当前列表
- **THEN** 同一会话的已读回执到达后，当前筛选下的列表及页头重新读取未读数。切换账号后到达的旧回执不触发刷新

### Requirement: Keep notification links useful after moderation

通知 SHALL 保留安全摘要和已读状态。举报提醒只允许展示当前公开的父帖标题。读取当前页时，按公开可见性判断跳转目标，不向用户披露内部审核原因。

#### Scenario: The original reply is no longer available

- **WHEN** 已经收到的回复被撤回、隐藏、删除或不再属于原帖，而原帖仍然公开
- **THEN** 提示原回复已不可查看。只允许打开原帖，不再定位失效的回复

#### Scenario: The post is no longer public

- **WHEN** 原帖不再公开或已不存在
- **THEN** 提示内容暂不可查看，不再提供无效跳转。该通知仍可单独标为已读，原帖重新公开后再次读取可恢复有效链接

#### Scenario: An old report notice captured a private revision

- **WHEN** a reporter reads an acknowledgement or resolution written by a previous version
- **THEN** only a currently public title MAY be shown. A missing or nonpublic post SHALL leave the title blank without changing progress or read receipts.
