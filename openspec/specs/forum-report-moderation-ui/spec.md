# forum-report-moderation-ui Specification

## Purpose

定义举报入口与举报处理队列的前端可见性、导航与接口调用契约，与用户端 **`forum-report-api`**、**`forum-moderation-delete-content`**（帖子详情与举报队列展开区内共用 **`DELETE`** 删帖 / 删回复能力）以及既有版主 JWT 推导规则对齐。
## Requirements
### Requirement: Authenticated member can open a report flow from post and reply surfaces

The frontend SHALL expose a report entry point on the forum post detail view and on each reply row (or equivalent reply list item) when the viewer is authenticated and both the target and the thread are readable and not deleted. The entry SHALL open a modal, drawer, or dedicated inline form where the user can submit optional `reason` text and, for persisted forum content, SHALL call `POST /api/forum/reports` with the correct `targetType` and `targetId`. Anonymous viewers SHALL navigate through sign-in before submitting a report when the UX requires authentication.

#### Scenario: Authenticated user reports a post from detail page

- **WHEN** a signed-in member views the post detail page and chooses report on the main post
- **THEN** the client SHALL submit `targetType=post` and `targetId` equal to the post id shown on that page

#### Scenario: Authenticated user reports a reply from the reply list

- **WHEN** a signed-in member chooses report on a reply
- **THEN** the client SHALL submit `targetType=reply` and `targetId` equal to that reply's id

#### Scenario: Reporter sees feedback on success or failure

- **WHEN** the report POST completes
- **THEN** the UI SHALL show explicit success messaging on success and user-visible error messaging on 4xx/5xx responses, including duplicate pending (409) when returned by the API

#### Scenario: An unavailable target

- **WHEN** the post is deleted or a reply is deleted
- **THEN** the client SHALL omit the report control for the deleted target and for replies under a deleted post

#### Scenario: A submission completes after the user leaves

- **WHEN** the user submits a report
- **THEN** repeated clicks while the request is pending SHALL NOT duplicate submission
- **AND** a response from a previous session, page or dismissed dialog SHALL NOT close a new dialog or clear its reason
- **AND** a failed request in the current dialog SHALL retain its reason and show feedback

### Requirement: Moderation shell exposes a report queue reachable from governance

The frontend SHALL expose a control on the moderation governance landing (route family **`/moderation`**) that navigates to the report queue **`/moderation/reports`** when the effective forum role is moderator or admin, using the same **`forumRole`** derivation rules as **`forum-moderation-sticky-ui`**. Unauthorized visitors SHALL be routed away from the queue page per router guards consistent with other moderation-only routes.

#### Scenario: Moderator opens report queue from governance

- **WHEN** a user whose effective forum role is moderator or admin opens **`/moderation`** and uses the report-queue entry control
- **THEN** navigation SHALL arrive at **`/moderation/reports`**

#### Scenario: Member gated from queue route

- **WHEN** a user whose effective forum role is **`member`** navigates toward **`/moderation/reports`**
- **THEN** routing SHALL send them to moderated guidance entry points as implemented (for example **`/moderation`**)

### Requirement: Report queue lists items and updates status via PATCH

The report queue view SHALL load data using **`GET /api/mod/reports`** with pagination and optional **`status`** filter aligned with backend buckets **`pending`**, **`rejected`**, and **`resolved`**. The UX SHALL **`default`** to listing **`pending`** items (explicit filter or **`status=pending`**); **`全部`** / **all statuses** aligns with **`status`** omitted on the **`GET`** request. Each row SHALL surface board labeling, timestamps, reporter display fields returned by API, canonical **`status`**, **`handledBySub` / `handledAtUtc`** when relevant, and **`acknowledgedAtUtc` / `acknowledgedBySub`** when set. Rows SHALL expose a workflow affordance (`pending`, `rejected`, `resolved`) that maps to **`PATCH /api/mod/reports/{reportId}`** with **`{ "status": "<bucket>" }`** where **`bucket`** matches the backend contract aliases above (`dismissed` / `acknowledged` acceptable where frontend maps them). Applying **`PATCH`** SHALL refresh or reconcile local list state on success.

Content removal (delete post, delete reply) SHALL call **`forum-moderation-delete-content`** **`DELETE`** endpoints from moderation surfaces: **post detail** and **report queue** when an expanded row exposes the same controls (shared component or equivalent), separately from **`PATCH`** on reports.

#### Scenario: Moderator loads paged queue

- **WHEN** a moderator or admin opens **`/moderation/reports`**
- **THEN** the client SHALL call **`GET /api/mod/reports`** with pagination aligned to backend conventions and **`status=pending`** by default unless the moderator selects **全部状态** (**`status`** omitted for all)
- **AND** results SHALL render in a readable list layout

#### Scenario: Handler sets status from queue

- **WHEN** a moderator or admin invokes a **`pending`** / **`rejected`** / **`resolved`** control on a report row
- **THEN** the client SHALL call **`PATCH /api/mod/reports/{reportId}`** with **`status`** set accordingly

#### Scenario: Queue handles forbidden and unauthorized errors

- **WHEN** the queue request returns HTTP 403 or HTTP 401
- **THEN** the UI SHALL show an explicit error or redirect consistent with other moderation routes

### Requirement: Report queue exposes warning and mute controls with required reason

The expanded report-queue row (or equivalent governance panel on `/moderation/reports`) SHALL expose controls to issue a **warning** or **mute** against the reported content author. The mute control SHALL offer preset durations **24 hours (default selected)**, **7 days**, and **30 days**. A **reason** text field SHALL be required before submit; the submit affordance SHALL remain disabled until `reason` is non-empty after trim. Successful calls SHALL use `POST /api/mod/users/{sub}/sanctions` or `POST /api/mod/reports/{reportId}/sanctions` with `reportId` set to the current queue item, `type`, `durationPreset` when muting, and `reason`. The UI SHALL surface `403 FORUM_MUTED` feedback only on the author's own compose surfaces (not on the moderation panel).

#### Scenario: Default mute duration is twenty-four hours

- **WHEN** a moderator opens the mute dialog from a report row
- **THEN** the duration selector SHALL default to twenty-four hours

#### Scenario: Submit disabled without reason

- **WHEN** the reason field is empty
- **THEN** warn and mute submit buttons SHALL be disabled

#### Scenario: Delete from queue sends reportId only

- **WHEN** a moderator deletes post or reply content from the expanded report row
- **THEN** the client SHALL call the moderation delete endpoint with `reportId` in the request body
- **AND** the client SHALL NOT prompt for a delete reason or notify the content author

### Requirement: Muted member sees compose blocking feedback

When a muted member attempts a blocked write from post compose or reply UI, the frontend SHALL display user-visible messaging derived from `FORUM_MUTED`, including localized `mutedUntilUtc` when returned by the API.

#### Scenario: Compose shows mute message

- **WHEN** a muted user submits a post and receives `403` with code `FORUM_MUTED`
- **THEN** the UI SHALL show that posting is restricted until the indicated time

### Requirement: Report queue exposes acknowledge action for pending items

The report queue expanded row SHALL expose an **已受理** (acknowledge) control for reports whose canonical `status` is `pending`. Invoking the control SHALL call `POST /api/mod/reports/{reportId}/acknowledge`. On success the row SHALL reflect `acknowledgedAtUtc` / `acknowledgedBySub` from the API without removing the item from the default pending filter. The control SHALL be disabled or replaced with an already-acknowledged indicator when `acknowledgedAtUtc` is present. Styling SHALL use `forum-tokens.css` variables and primary actions via `el-button type="primary"` where applicable.

#### Scenario: Moderator acknowledges from queue

- **WHEN** a moderator expands a pending report row and clicks acknowledge
- **THEN** the client SHALL POST to `/api/mod/reports/{reportId}/acknowledge`
- **AND** the row SHALL show acknowledged state on success

#### Scenario: Acknowledge button hidden or disabled for closed reports

- **WHEN** a report row has canonical status `resolved` or `rejected`
- **THEN** the acknowledge control SHALL NOT be offered

### Requirement: Report queue exposes evidence export for closed reports only

The report queue view on **`/moderation/reports`** SHALL expose an **导出证据包** control for report rows whose canonical **`status`** is **`resolved`** or **`rejected`**. The control SHALL call **`GET /api/mod/reports/{reportId}/evidence`** and trigger a browser download of the returned zip archive. The control SHALL NOT be offered for **`pending`** rows (including rows that have been acknowledged but remain pending). When export is unavailable because the report is not closed, the UI SHALL omit the control or show it disabled with user-visible guidance that export is available after the report is closed. The primary export action SHALL use **`el-button type="primary"`** and styling SHALL use **`forum-tokens.css`** variables consistent with other moderation actions.

#### Scenario: Moderator exports evidence for closed report

- **WHEN** a moderator views a report row with canonical status `resolved` or `rejected`
- **THEN** an export control SHALL be visible
- **WHEN** the moderator activates export
- **THEN** the client SHALL request `GET /api/mod/reports/{reportId}/evidence` with blob response handling
- **AND** the browser SHALL download a zip file

#### Scenario: Pending report has no export control

- **WHEN** a report row has canonical status `pending`
- **THEN** the export evidence control SHALL NOT be enabled for download

#### Scenario: Export error surfaces user-visible feedback

- **WHEN** export returns HTTP 400 with code `REPORT_NOT_CLOSED` or HTTP 404 with code `EVIDENCE_EXPIRED` or `REPORT_NOT_FOUND`
- **THEN** the UI SHALL show an explicit error message

### Requirement: Report queue reflects the current query and confirmed post state

The report queue SHALL show only the result of the latest requested status and page. An obsolete response MUST NOT replace its rows or total, show a stale error or end loading for the current request. Governance controls SHALL reflect confirmed changes for the same post without changing other posts.

#### Scenario: A moderator changes status while another page is loading

- **WHEN** a moderator changes the status filter from a later page
- **THEN** the queue SHALL request page one once with the selected filter
- **AND** an earlier response SHALL NOT change the latest result, including an empty result

#### Scenario: A report is refreshed

- **WHEN** a moderator refreshes the list by acknowledging or updating a report
- **THEN** the queue SHALL refresh the expanded preview if the report remains visible and clear the selection otherwise
- **AND** late preview responses from the previous list SHALL NOT replace the current preview

#### Scenario: Multiple reports target the same post

- **WHEN** a moderator successfully toggles sticky, featured or reply lock from a report
- **THEN** reopening that report or another report about the same post SHALL reflect the confirmed state
- **AND** a failed action SHALL NOT apply its requested state, and unrelated posts SHALL remain unchanged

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
