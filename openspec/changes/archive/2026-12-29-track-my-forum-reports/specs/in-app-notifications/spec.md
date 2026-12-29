## ADDED Requirements

### Requirement: Notification links to a reporter's own progress

受理和结案通知 SHALL 在现有摘要、原帖入口和单条已读操作之外提供安全的本人进度入口。

#### Scenario: Follow an acknowledged or closed notification

- **WHEN** 收件人打开受理或结案提醒
- **THEN** 只有仍存在且属于收件人的可用举报才允许链接到本人进度。原帖移除不妨碍读取本人进度
- **AND** 选择进度只标记这一条通知已读。其他类型、其他人的举报、已清理或未揭露的举报不提供进度编号

#### Scenario: Restricted content or notification delivery failure

- **WHEN** 处理不可公开的内容或提醒投递失败
- **THEN** 新提醒不采集非公开标题。投递失败不影响已经保存的举报进度，本人仍可从个人中心查询

## MODIFIED Requirements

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
