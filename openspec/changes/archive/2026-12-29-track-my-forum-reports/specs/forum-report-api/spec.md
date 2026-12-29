## ADDED Requirements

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
