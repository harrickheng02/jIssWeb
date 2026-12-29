## Purpose

站内通知：收件人与 JWT `sub` 一致、已读未读、列表分页、与论坛回复事件的最小联动；不包含站外通道与站内信会话。
## Requirements
### Requirement: Notification recipient identity

The system SHALL persist each in-app notification with a recipient key `RecipientSubId` that MUST equal the intended recipient's user identifier, and that identifier MUST match JWT `sub` and user-service primary key semantics per `openspec/specs/token-identity-consistency`.

#### Scenario: Recipient is not client-supplied for list

- **WHEN** a client requests the current user's notification list or read-state mutations
- **THEN** the effective recipient filter SHALL use only `sub` from the validated token
- **AND** the service SHALL NOT honor a client-provided user id that differs from `sub` for selecting rows

### Requirement: Reply event creates a notification for post author

When a reply is successfully created on a post, the system SHALL create an in-app notification addressed to the post author's stored author key when that key is not equal to the reply author's `sub`.

#### Scenario: Another user replies

- **WHEN** an authenticated user creates a reply on a post whose persisted author key differs from the reply author's `sub`
- **THEN** the system SHALL persist a notification whose `RecipientSubId` equals the post author's key and whose payload references the post and reply per implementation contract

#### Scenario: Author replies to own post

- **WHEN** the reply author's `sub` equals the post author's stored key
- **THEN** the system SHALL NOT create a self-addressed reply notification for that event

### Requirement: Authenticated notification list with pagination

The system SHALL expose an authenticated HTTP endpoint that returns the current user's notifications in reverse chronological order with stable pagination parameters documented in the implementation contract.

#### Scenario: Authenticated list

- **WHEN** a client with a valid Bearer token requests the notification list with valid pagination parameters
- **THEN** the response SHALL include only notifications whose `RecipientSubId` equals the caller's `sub`
- **AND** each item SHALL expose read state and fields needed to render a summary and deep link to the related post or reply
- **AND** the list ordering SHALL be stable for incremental client refresh by sorting by `(CreatedAtUtc desc, Id desc)` or an equivalent stable key

#### Scenario: Unauthenticated list rejected

- **WHEN** a client without a valid token requests the notification list
- **THEN** the response SHALL be 401

### Requirement: Mark notification read state

The system SHALL expose authenticated operations to mark one notification as read and to mark all notifications for the current user as read, with idempotent behavior when applied repeatedly.

#### Scenario: Mark one read

- **WHEN** the caller marks a notification id that belongs to the current user as read
- **THEN** subsequent reads of that row SHALL indicate read state
- **AND** the read timestamp SHALL remain the first-read timestamp for that row when the operation is applied repeatedly
- **AND** attempting to mark another user's notification SHALL not leak existence (403 or 404 per uniform policy)

#### Scenario: Mark all read

- **WHEN** the caller requests mark-all-read for the current user
- **THEN** all that user's notifications SHALL be read state
- **AND** each row's read timestamp SHALL remain the first-read timestamp when the operation is applied repeatedly

### Requirement: Notification list empty and failure handling for UI contract

The notification list capability SHALL be defined such that clients can distinguish an empty result from a failed request (HTTP non-success or unified error contract), to support empty-state and error-state rendering.

#### Scenario: Empty page is valid

- **WHEN** the user has zero notifications and requests the first page
- **THEN** the response SHALL be success with an empty items array or equivalent pagination shape

### Requirement: ReportResolved notification type is defined and persisted

The system SHALL define `InAppNotificationTypes.ReportResolved = "ReportResolved"` as a valid notification type constant. `InAppNotificationRecord` SHALL include a nullable field `ReportId` (string?) used as part of the idempotency key for report-related notification types. `ForumMongoSetup` SHALL maintain a sparse unique compound index on `(ReportId, Type)` in the `forum_in_app_notifications` collection. Documents with a null `ReportId` SHALL NOT be affected by this index. Duplicate inserts for the same `(ReportId, Type)` pair SHALL fail with duplicate-key error and SHALL be treated as silent skip by callers.

#### Scenario: Sparse index does not affect ReplyToPost notifications

- **WHEN** a `ReplyToPost` notification is inserted with `ReportId = null`
- **THEN** the insert SHALL succeed without unique constraint violation

#### Scenario: Second ReportResolved notification for same ReportId is rejected

- **WHEN** a `ReportResolved` notification with a given `ReportId` already exists
- **AND** an attempt is made to insert another notification with the same `ReportId` and `Type=ReportResolved`
- **THEN** the insert SHALL fail with a duplicate-key error
- **AND** the calling code SHALL treat this as a silent skip (no error propagated)

#### Scenario: ReportAcknowledged and ReportResolved share ReportId without conflict

- **WHEN** a `ReportAcknowledged` notification exists for `ReportId=R1`
- **AND** a `ReportResolved` notification is inserted for the same `ReportId=R1`
- **THEN** both documents SHALL exist

### Requirement: Notification list maps ReportResolved type for display

The `GET /api/forum/notifications` response SHALL correctly handle `ReportResolved` type notifications in its DTO mapping:

- `ActorId` SHALL be an empty string.
- `ActorDisplayName` SHALL return the fixed string `"系统"` (not resolved via `ForumAuthorDisplayResolver`, since `ActorSubId` is empty and no user lookup is needed).
- `PostTitle` SHALL use the current title of the published parent post identified by the notification. If the post is missing or no longer public the response SHALL use `""` and `linkState = "unavailable"`. The list MUST NOT expose a stored title as a fallback or rewrite the stored record.
- `PostId` SHALL contain the deep-link post ID as stored.
- The `read` field SHALL follow the existing read/unread semantics.

#### Scenario: ReportResolved notification appears in list with system actor

- **WHEN** the current user has a `ReportResolved` notification
- **AND** they request `GET /api/forum/notifications`
- **THEN** the item SHALL have `Type = "ReportResolved"`, `ActorId = ""`, and `ActorDisplayName = "系统"`

#### Scenario: Private or missing parent of a ReportResolved notification

- **WHEN** the parent of a `ReportResolved` notification is unavailable, even if the stored title is nonempty
- **THEN** the DTO `PostTitle` SHALL be empty and the frontend SHALL render "内容已移除" without a link to the post
- **AND** the notification SHALL retain its read state and any permitted link to the recipient’s own progress

#### Scenario: ReportResolved notification supports mark-read operations

- **WHEN** the caller marks a `ReportResolved` notification as read via `POST /api/forum/notifications/{id}/read`
- **THEN** the notification SHALL be marked read using the existing mark-read semantics

#### Scenario: Unread count includes unread ReportResolved notifications

- **WHEN** the current user has one or more unread `ReportResolved` notifications
- **THEN** `GET /api/forum/notifications/unread-count` SHALL include them in the count

#### Scenario: A different title is public after resolution

- **WHEN** the parent is public with a new title and the saved title is empty or outdated
- **THEN** the response SHALL show only the current public title and SHALL leave the original snapshot unchanged

### Requirement: Forum warning sanction notifies the target user

When a warning sanction is successfully created through the moderation flow, the Model service SHALL insert an in-app notification to the sanctioned user's `sub` with `Type = "ForumWarning"`, `ActorSubId` empty (system behavior), and a summary message that a community rule violation was recorded without disclosing moderator identity or report adjudication details.

#### Scenario: Warning creates notification

- **WHEN** a moderator successfully issues `type=warning` against user U
- **THEN** a notification SHALL exist with `RecipientSubId=U` and `Type=ForumWarning`

#### Scenario: Warning notification lists in inbox

- **WHEN** user U fetches their notification list after a warning
- **THEN** the item SHALL render with system actor labeling consistent with other system notifications

### Requirement: ReportAcknowledged notification type is defined and persisted

The system SHALL define `InAppNotificationTypes.ReportAcknowledged = "ReportAcknowledged"` as a valid notification type constant. Documents of this type SHALL use the same `ReportId`, `PostId`, `PostTitle`, and empty `ActorSubId` field conventions as `ReportResolved`.

#### Scenario: ReportAcknowledged coexists with ReportResolved for same report

- **WHEN** both notification types exist for the same `ReportId`
- **THEN** both inserts SHALL succeed under the composite idempotency index

### Requirement: Notification list maps ReportAcknowledged type for display

The `GET /api/forum/notifications` response SHALL handle `ReportAcknowledged` notifications:

- `ActorId` SHALL be an empty string.
- `ActorDisplayName` SHALL return `"系统"`.
- `PostTitle` SHALL use the current title of the published parent post identified by the notification. If the post is missing or no longer public the response SHALL use `""` and `linkState = "unavailable"`. The list MUST NOT expose a stored title as a fallback or rewrite the stored record.
- `PostId` SHALL contain the deep-link post ID.

The frontend SHALL display text equivalent to「您对《PostTitle》的举报已受理，正在处理」. An empty title SHALL render as「内容已移除」without a link to the post.

#### Scenario: ReportAcknowledged appears in list with system actor

- **WHEN** the current user has a `ReportAcknowledged` notification
- **AND** they request `GET /api/forum/notifications`
- **THEN** the item SHALL have `Type = "ReportAcknowledged"`, `ActorId = ""`, and `ActorDisplayName = "系统"`

#### Scenario: An acknowledgement contains a historical title

- **WHEN** the parent is hidden and later published under a different title
- **THEN** the list SHALL return an empty title while hidden and only the new public title after publication
- **AND** neither read SHALL change the stored title, the read receipt or access to the recipient’s own report progress

### Requirement: A public inquiry reaches its recipient

系统 SHALL 在质询帖首次可公开阅读且回应窗口有效时仅通知被提问者，通知可跳转至对应帖子。站内通知 MUST NOT 返回目标标识、内部任务或指认信息。

#### Scenario: Normal publication and reply

- **WHEN** 已购技能的用户发起质询且直接发布
- **THEN** 被提问者可从通知查看问题并回复。第三人回复不能代替被提问者回应

#### Scenario: Review before delivery

- **WHEN** 质询处于待审状态
- **THEN** 审核通过前不得通知，重复通过同一帖不重复通知，已拒绝或过期的任务不补发

#### Scenario: Notification write is interrupted

- **WHEN** 质询帖已公开但通知暂时写入失败
- **THEN** 发帖人仍得到已发布回执，收件人下次读取通知或未读数时补发有效通知，重试不重复发帖、扣次或重置已读

### Requirement: Show a private reward as a system notice

揭露已完成的奖励通知 SHALL 以系统身份呈现，仅通过本人的命中事件获取实际奖励积分。新旧数据均 MUST NOT 透出被指认者账号或内部事件号。

#### Scenario: Earlier release and variable bounty

- **WHEN** 本人读取含旧版操作人字段的已释放奖励通知
- **THEN** 页面显示本人的实际奖励与公开帖子链接，隐藏旧操作人身份。未释放的通知不可见，事件缺失时不得虚构金额

### Requirement: Inquiry reminders are independent of notification read state

系统 SHALL 提供从通知页找回收到的质询的入口，已读标记和实际回应状态独立。

#### Scenario: A read notification still needs a response

- **WHEN** 收件人已读通知或批量标为已读
- **THEN** 未回应且仍有效的公开质询仍能从个人列表找到。打开列表不改变任何通知的已读状态

#### Scenario: Repeated approvals

- **WHEN** 待审质询首次公开，同一内容再次审核或投递重试
- **THEN** 未回应且仍有效的质询仅向收件人提供一次通知。重复处理不得重置期限或已读状态。中断期间已按时公开回复的收件人无须再次收到提醒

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

### Requirement: Notification links to a reporter's own progress

受理和结案通知 SHALL 在现有摘要、原帖入口和单条已读操作之外提供安全的本人进度入口。

#### Scenario: Follow an acknowledged or closed notification

- **WHEN** 收件人打开受理或结案提醒
- **THEN** 只有仍存在且属于收件人的可用举报才允许链接到本人进度。原帖移除不妨碍读取本人进度
- **AND** 选择进度只标记这一条通知已读。其他类型、其他人的举报、已清理或未揭露的举报不提供进度编号

#### Scenario: Restricted content or notification delivery failure

- **WHEN** 处理不可公开的内容或提醒投递失败
- **THEN** 新提醒不采集非公开标题。投递失败不影响已经保存的举报进度，本人仍可从个人中心查询

### Requirement: Discussion reminders and decisions in the system inbox

Authors SHALL receive a private system notification with fixed guidance, feedback and review controls. Operators' decisions SHALL generate distinct private result notifications. Author responses MUST NOT expose model output, confidence, account identifiers or reviewer identities. Reminder actions SHALL remain usable if the underlying content becomes unavailable.

#### Scenario: Reminder for a reply

- **WHEN** a reply triggers a reminder
- **THEN** the post author SHALL retain their normal reply notification and only the reply author SHALL see the reminder with a link to the available reply

#### Scenario: Read, review and withdrawal

- **WHEN** the user marks a reminder as read, requests review, and the operator withdraws it
- **THEN** reading SHALL NOT count as feedback and the status SHALL update without replacing the initial read time or sending duplicate results

#### Scenario: Failed or late response

- **WHEN** a reaction fails or the account changes while a response is in flight
- **THEN** the inbox SHALL support recovery and MUST NOT apply a stale response to another session
