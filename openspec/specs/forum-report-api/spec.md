# forum-report-api Specification

## Purpose

定义论坛举报在 Model.Api 侧的持久化、鉴权边界与 REST 契约；**已结案单据**在 **`forum_reports`** 中按配置 **`Forum:ReportRetention`** 周期清理，**`forum_report_evidence_snapshots`** 与工单同期清理，**`forum_moderation_audit`** 另计。管理端列表与 `PATCH` 使用规范状态 **`pending` / `rejected` / `resolved`**；存量 `dismissed` / `acknowledged` 在查询过滤、列表展示与 `PATCH` 请求体中分别视为 **`rejected` / `resolved`**。**举报工单结案（`resolved`/`rejected`）与受理（acknowledge）** 写入 **`forum_moderation_audit`**，含 `Metadata.postId` 供帖线程审计查询；结案另写证据 snapshot 并支持 **`GET /api/mod/reports/{id}/evidence`** zip 导出（见 **`forum-report-evidence-export`**）。**硬删除帖子或回复** 由 **`forum-moderation-delete-content`** 的 `DELETE` 端点完成，并写入对应审计动作。
## Requirements
### Requirement: Authenticated user can submit a forum report for a post or reply

The system SHALL expose `POST /api/forum/reports` for authenticated clients to create a report targeting either a forum post or a forum reply. The request body SHALL include `targetType` with value exactly `post` or `reply`, `targetId` identifying the persisted target, and MAY include `reason` as a short string. The system SHALL persist the reporter identity from JWT `sub`, the resolved board scope for authorization filtering, timestamps, and an initial report `status` of `pending`. A newly reported target and its parent thread SHALL NOT be deleted, unreleased or another author’s draft. Knowing an ID SHALL NOT confer access to read the target. The system SHALL reject unauthenticated callers with HTTP 401 and the uniform error envelope.

#### Scenario: Member submits report for existing post

- **WHEN** a client with a valid Bearer token calls `POST /api/forum/reports` with `targetType=post` and `targetId` equal to an eligible non-deleted post id
- **THEN** the response SHALL be successful
- **AND** a new report record SHALL exist with `status=pending` and `reporterSub` equal to the caller's `sub`

#### Scenario: Member submits report for existing reply

- **WHEN** a client with a valid Bearer token calls `POST /api/forum/reports` with `targetType=reply` and `targetId` equal to an eligible non-deleted reply id in an eligible, non-deleted thread
- **THEN** the response SHALL be successful
- **AND** a new report record SHALL exist with `status=pending` and correct target references

#### Scenario: Unauthenticated submit rejected

- **WHEN** a client without a valid Bearer token calls `POST /api/forum/reports`
- **THEN** the response SHALL be HTTP 401 with the uniform error envelope

#### Scenario: Missing or invalid target rejected

- **WHEN** an authenticated client calls `POST /api/forum/reports` for a deleted or unknown target
- **THEN** the response SHALL be HTTP 404 with the uniform error envelope

#### Scenario: Duplicate pending report rejected

- **WHEN** an authenticated client calls `POST /api/forum/reports` and a report already exists with the same `reporterSub`, `targetType`, `targetId`, and `status=pending`
- **THEN** the response SHALL be HTTP 409 with the uniform error envelope and a documented error code

#### Scenario: Private targets and deleted parents are unavailable for new reports

- **WHEN** a member submits a report on another author’s draft, on an unreleased thread or on a reply whose thread is deleted, unreleased or another author’s draft
- **THEN** the service SHALL return 404 with the existing missing-target error and SHALL NOT create a report
- **AND** visibility of a deleted target for audit or author access SHALL NOT grant an exception

#### Scenario: A known target becomes pending

- **WHEN** a member submits the ID of a pending post or a pending reply in an eligible thread
- **THEN** the report SHALL be accepted under the ordinary duplicate rules even if the caller can no longer read the content
- **AND** the receipt SHALL NOT include the target body or grant access to the content

### Requirement: Moderators and admins can list forum reports within scope

The system SHALL expose `GET /api/mod/reports` for authenticated clients whose effective forum role is moderator or admin per `token-identity-consistency`. The response SHALL be paginated using query parameters aligned with existing forum moderation list conventions (`page`, `pageSize`, optional `status`). Administrators SHALL receive reports across all boards. Moderators SHALL receive only reports whose persisted board identifier is in the caller's moderator scope when that scope is constrained; moderator authorization SHALL follow the same board-scope rules used for moderator-only post operations in `forum-moderation-post-ops`. Query parameter `status` when present SHALL accept buckets `pending`, `rejected`, or `resolved`, where **`rejected`** matches stored `rejected` and legacy `dismissed`, and **`resolved`** matches stored `resolved` and legacy `acknowledged`. List item payloads SHALL expose canonical `status` after that mapping, reporter and target fields, board labeling, timestamps, and `handledBySub` / `handledAtUtc` when set. List item payloads SHALL also expose nullable `acknowledgedAtUtc` and `acknowledgedBySub` when an acknowledge action has occurred while the report remains pending. List item payloads SHALL **omit** a `resolutionCode` field in the public API contract. Callers without sufficient forum role SHALL receive HTTP 403.

#### Scenario: Admin lists reports

- **WHEN** a client with effective forum role `admin` requests `GET /api/mod/reports`
- **THEN** the response SHALL be successful
- **AND** items MAY include reports from any board

#### Scenario: Moderator lists only scoped reports

- **WHEN** a client with effective forum role `moderator` requests `GET /api/mod/reports` with scope limited to certain boards
- **THEN** every returned item SHALL have board scope compatible with moderator authorization for that board

#### Scenario: Member cannot list reports

- **WHEN** a client with effective forum role `member` requests `GET /api/mod/reports`
- **THEN** the response SHALL be HTTP 403 with the uniform error envelope

#### Scenario: Acknowledged pending report exposes acknowledge metadata

- **WHEN** a pending report has been acknowledged
- **THEN** the list item SHALL include non-null `acknowledgedAtUtc` and `acknowledgedBySub`
- **AND** canonical `status` SHALL remain `pending`

### Requirement: Moderators and admins update report workflow status

The system SHALL expose `PATCH /api/mod/reports/{reportId}` for authenticated moderators and administrators. The request body SHALL be JSON with a **`status`** string. Accepted values SHALL be **`pending`**, **`rejected`**, **`resolved`**, **`dismissed`** (stored as **`rejected`**), **`acknowledged`** (stored as **`resolved`**); other values SHALL yield **`400`** with the uniform error envelope. The handler SHALL apply the mapped stored status **regardless of the report's prior status**, allowing repeat transitions between terminal states and reopen flows into **`pending`**. When **`status`** maps to **`pending`**, the system SHALL clear `handledBySub`, `handledAtUtc`, and `resolutionCode` on the report. When **`status`** maps to **`rejected`** or **`resolved`**, the system SHALL set `handledBySub` to the caller's **`sub`**, set `handledAtUtc`, and clear `resolutionCode` on the report for this workflow. On a successful transition into a terminal closed state (`resolved` or `rejected`), the system SHALL append a moderation audit record with `targetType=report`, `targetId` equal to the report id, action `report.resolve` or `report.reject` respectively, and metadata including `reportId`, `postId`, and `boardId` derived from the report, and SHALL attempt to write an evidence snapshot per `forum-report-evidence-export`. Idempotent HTTP retries that would duplicate the same terminal transition audit (same action and same `HandledAtUtc` as already recorded for that report) SHALL NOT create a second audit row. Reopening and closing again SHALL create a new audit row when `HandledAtUtc` changes. Audit write failure SHALL NOT fail the PATCH response. Evidence snapshot write failure SHALL NOT fail the PATCH response. Administrators MAY update any report. Moderators SHALL succeed only when the report's **`boardId`** satisfies their moderator scope; otherwise **`403`**. Missing report **`404`**.

After a successful status update to a terminal closed state (`resolved` or `rejected`), the system SHALL attempt to write a `ReportResolved` in-app notification to the reporter per the `report-resolved-notification` capability. This notification write SHALL be idempotent (duplicate-key conflict is silently ignored) and SHALL NOT cause the PATCH response to fail.

Post and reply deletion SHALL use **`forum-moderation-delete-content`** **`DELETE`** endpoints from moderation surfaces: **post detail** and **expanded report-queue rows** where the same governance controls are exposed (shared component or equivalent). This **`PATCH`** SHALL update report workflow status only.

#### Scenario: Moderator sets status inside board scope

- **WHEN** a moderator calls `PATCH /api/mod/reports/{reportId}` with `{ "status": "rejected" }` for a report whose board is inside their moderator scope
- **THEN** the response SHALL be successful
- **AND** the stored status SHALL equal `rejected`
- **AND** `handledBySub` SHALL equal the moderator's `sub`
- **AND** a `ReportResolved` notification SHALL be written for the report's `ReporterSub`
- **AND** a moderation audit row with action `report.reject` and `Metadata.postId` SHALL exist
- **AND** an evidence snapshot SHALL exist for that report and `HandledAtUtc`

#### Scenario: Moderator forbidden out of scope

- **WHEN** a moderator calls `PATCH /api/mod/reports/{reportId}` with a valid `status` for a report whose board lies outside their scope
- **THEN** the response SHALL be HTTP 403 with the uniform error envelope

#### Scenario: Authorized caller transitions between terminal states or reopens

- **WHEN** an authorized moderator or administrator calls **`PATCH`** on a report that is already **`rejected`** or **`resolved`** and supplies a **`status`** that differs from its current canonical bucket (`pending`, `rejected`, or `resolved`)
- **THEN** the response SHALL succeed when scope allows
- **AND** the persisted report SHALL reflect the newly requested canonical status and updated handler fields consistent with rules above

#### Scenario: Alias status values normalize to canonical stores

- **WHEN** a caller submits `{ "status": "dismissed" }`
- **THEN** the persisted status SHALL equal `rejected`
- **WHEN** a caller submits `{ "status": "acknowledged" }`
- **THEN** the persisted status SHALL equal `resolved`

#### Scenario: Reopening a report does not trigger a notification

- **WHEN** an authorized caller calls `PATCH /api/mod/reports/{reportId}` with `{ "status": "pending" }` to reopen a report
- **THEN** the response SHALL succeed
- **AND** NO new `ReportResolved` notification SHALL be written

### Requirement: Closed forum report documents expire from primary storage

The system SHALL periodically remove **`forum_reports`** documents whose stored **`status`** is a terminal closed bucket (**`rejected`** / **`resolved`**, **including legacy `dismissed` / **`acknowledged`**) and whose **`HandledAtUtc`** is **strictly older** than a configured retention horizon in UTC days. **`pending`** rows SHALL remain. Retention **`DeleteMany`** SHALL target **`forum_reports`** and matching **`forum_report_evidence_snapshots`** documents whose **`HandledAtUtc`** is strictly older than the same horizon; **`forum_moderation_audit`** rows remain until handled by separate archival or retention policies. Scheduling, enable switch, **`ClosedRetentionDays`**, **`IntervalHours`**, and startup delay SHALL be configurable under **`Forum:ReportRetention`** in application configuration.

#### Scenario: Expired closed reports are removed

- **WHEN** the retention background job runs
- **AND** there exist `forum_reports` documents with a terminal status whose `HandledAtUtc` is older than the configured `ClosedRetentionDays` horizon
- **THEN** those documents SHALL be deleted from `forum_reports`
- **AND** `pending` documents SHALL remain unaffected

#### Scenario: Expired evidence snapshots are removed in the same job

- **WHEN** the retention background job runs
- **AND** there exist `forum_report_evidence_snapshots` documents whose `HandledAtUtc` is older than the configured `ClosedRetentionDays` horizon
- **THEN** those snapshot documents SHALL be deleted
- **AND** `forum_moderation_audit` documents SHALL remain unaffected

### Requirement: Moderators and admins can acknowledge pending reports

The system SHALL expose `POST /api/mod/reports/{reportId}/acknowledge` for authenticated moderators and administrators. The handler SHALL succeed only when the report's canonical status is `pending`. On success the system SHALL set `AcknowledgedAtUtc` to the current UTC time and `AcknowledgedBySub` to the caller's `sub`, SHALL NOT change persisted workflow `status` (which remains `pending`), SHALL attempt to write a `ReportAcknowledged` notification per `report-acknowledged-notification`, SHALL append at most one moderation audit record with action `report.acknowledge`, `targetType=report`, `targetId` equal to the report id, and metadata including `reportId`, `postId`, and `boardId`, and SHALL return the updated list item DTO including acknowledge fields. Duplicate acknowledge requests SHALL NOT create duplicate audit rows. Audit write failure SHALL NOT fail the acknowledge response. Administrators MAY acknowledge any report. Moderators SHALL succeed only when the report's `boardId` is within their moderator scope; otherwise HTTP **403**. Missing report **404**. Non-pending report **400**.

#### Scenario: Moderator acknowledges pending report in scope

- **WHEN** a moderator calls `POST /api/mod/reports/{reportId}/acknowledge` for a pending report in their board scope
- **THEN** the response SHALL be successful
- **AND** `status` SHALL remain `pending`
- **AND** `acknowledgedAtUtc` and `acknowledgedBySub` SHALL be set
- **AND** a moderation audit row with action `report.acknowledge` SHALL exist

#### Scenario: Acknowledge forbidden out of scope

- **WHEN** a moderator calls acknowledge for a report outside their board scope
- **THEN** the response SHALL be HTTP 403

#### Scenario: Acknowledge on closed report rejected

- **WHEN** acknowledge is called on a report with canonical status `resolved` or `rejected`
- **THEN** the response SHALL be HTTP 400

#### Scenario: Repeated acknowledge is idempotent for audit

- **WHEN** acknowledge succeeds twice for the same pending report due to client retry
- **THEN** at most one `report.acknowledge` audit row SHALL exist for that report id

### Requirement: Report visibility follows the actual target and a verifiable board

The service SHALL retain reports on ordinary content without inventing a board assignment, and SHALL exclude unreleased content from report actions.

#### Scenario: The title maps to several configured boards

- **WHEN** a member reports an existing post or reply on a board whose title matches multiple configured IDs
- **THEN** the system SHALL accept the report with the original title and an empty board ID, and only an administrator SHALL have access to this report
- **AND** an unknown board title SHALL continue to return 404

#### Scenario: An old report refers to an unreleased target

- **WHEN** an operator tries to use the report for moderation, warning, muting or evidence export
- **THEN** the request SHALL use the existing missing-report response for that operation
- **AND** it SHALL NOT call the sanction service, mutate content or generate moderation records or notifications
- **AND** an ordinary report referencing a purged target SHALL keep its existing evidence and missing-target behavior

### Requirement: Reporters may follow their own reports

系统 SHALL 提供仅本人可访问的举报分页和单条查询，支持筛选、计数、原文定位和当前进度。所有个人响应禁止缓存。

#### Scenario: Owner and report scope

- **WHEN** 用户查看本人举报或指定编号的详情
- **THEN** 未登录返回 401。登录后仅返回本人尚未清理的记录。治理权限或指定他人的账号参数不会扩大该范围
- **AND** 缺失、已清理、未揭露或属于他人的编号统一返回 404。未揭露目标或其回复不进入分页或统计

#### Scenario: Progress filters and deterministic paging

- **WHEN** 选择全部、待受理、处理中或已结案
- **THEN** 按当前进度筛选后再分页，按提交时间及编号倒序，返回每个范围的总数。空值、重复或无效状态及越界分页均返回 400
- **AND** 受理时间区分待受理与处理中。历史 acknowledged、dismissed 分别对应已处理与已驳回。重开后按新状态展示

#### Scenario: Post and reply identifiers overlap

- **WHEN** 帖子和回复沿用相同编号，只有其中一项尚未揭露
- **THEN** 按举报类型、记录的父帖及回复实际父帖判断可见性。列表、数量、详情与通知保持一致，不因其他集合中的同号记录隐藏公开目标

#### Scenario: Reporter information boundary

- **WHEN** 打开本人提交的记录
- **THEN** 仅详情包含本人提交的说明。只允许公开且归属正确的举报目标返回标题及可用链接
- **AND** 普通内容被隐藏、删除或缺失时保留本人提交和进度，不披露被举报人、受理人、处理人、内部依据、证据或处罚

### Requirement: Track the original submission through retries

举报流程 SHALL 允许本人安全地核对重复提交，并保证交错处理不会使个人进度倒退。

#### Scenario: An active report already exists

- **WHEN** 对同一目标重复提交且当前仍有本人进行中的记录
- **THEN** 仍返回 409 与原错误码，附带的回执仅包含本人已有记录的编号，不覆盖本人原说明

#### Scenario: Acknowledging twice or reopening against a newer report

- **WHEN** 重复受理、受理与结案交错，或重开时已有同一人的同目标进行中举报
- **THEN** 保留同一轮首次受理时间，已结案记录不得追加新的受理。冲突的重开返回 409，原结案与新举报均保留

#### Scenario: Change based on an outdated queue item

- **WHEN** 治理请求提供队列所见的 `expectedUpdatedAtUtc`
- **THEN** 先核对权限，再核对本次操作的依据。旧时间返回 409 与 `REPORT_CHANGED`，不修改工单、不发提醒、不新增审计或证据
- **AND** 对缺省参数保持兼容。显式空值、重复参数或无效时间被拒绝。连续更新时用于核对的时间必须能区分相邻操作

#### Scenario: Missing parent on a legacy ticket

- **WHEN** a duplicate submission matches the same reporter, target type and validated target but the stored parent is absent
- **THEN** the original pending ticket ID SHALL be returned. A conflicting stored parent MUST NOT qualify.
