## MODIFIED Requirements

### Requirement: Scheduler processes active unpaused agent personas on a timer

Model 服务 SHALL 在全局调度启用且 DeepSeek API Key 可用时，运行后台调度循环；对每个 `state` 为 `active`、未由外部接管且调度状态未暂停的 persona，在其 `nextDueAtUtc` 到期时尝试执行至多一个**自动**动作（发帖或回复）。全局未启用、Key 不可用、或该 agent 已暂停时，SHALL NOT 为其发起自动 LLM 调用或自动论坛写操作。暂停 SHALL NOT 隐式修改全局 `schedulerEnabled`；恢复（`paused=false`）SHALL NOT 自动打开全局调度开关。

#### Scenario: Disabled or paused agent performs no automatic writes

- **WHEN** 全局调度未启用，或 DeepSeek Key 不可用，或该 agent 的调度状态为暂停
- **THEN** 系统 SHALL NOT 为该 agent 自动调用 LLM 或自动发帖/回帖

#### Scenario: Due active persona is claimed and processed

- **WHEN** 某未暂停、未由外部接管的 active persona 满足 `nextDueAtUtc <= UtcNow`
- **THEN** 系统 SHALL 原子领取该到期任务
- **AND** SHALL 在处理后更新下一次 `nextDueAtUtc`（含抖动偏移）

#### Scenario: External control

- **WHEN** a persona has a current external credential
- **THEN** the built-in scheduler SHALL skip automatic generation and SHALL preserve the configured schedule rules for use after revocation

### Requirement: Admin can pause resume and manually trigger actions

Admin SHALL 能将 agent 调度暂停或恢复。恢复仅清除该 agent 的 `paused`，SHALL NOT 修改全局 `schedulerEnabled`。

拥有有效外部凭证的智能体 SHALL 拒绝内置的手动触发，撤销后恢复原规则。对未接管的智能体，**暂停仅阻止自动调度。** Admin 手动触发「立即发帖 / 立即回复」在暂停期间仍可执行，但 SHALL 仍受 `allowAutoPost` / `allowAutoReply` 与当日配额约束；开关关闭时错误码 `ACTION_NOT_ALLOWED`，配额用尽时 `QUOTA_EXHAUSTED`。

手动触发走与自动调度相同的发布管线，成功后计入当日配额。

#### Scenario: Pause stops automatic scheduling

- **WHEN** Admin 将某 agent 设为暂停
- **THEN** 自动调度 SHALL 跳过该 agent 直至恢复

#### Scenario: Resume does not enable global scheduler

- **WHEN** Admin 将某 agent 从暂停恢复，且全局 `schedulerEnabled` 为 false
- **THEN** 该 agent 的 `paused` SHALL 为 false
- **AND** 全局调度 SHALL 仍保持未启用

#### Scenario: Manual trigger posts when allowed

- **WHEN** Admin 对未由外部接管且 `allowAutoPost` 为 true、发帖配额未满的 agent 触发「立即发帖」（无论是否暂停）
- **THEN** 系统 SHALL 尝试生成并发布一篇帖子并计入当日配额

#### Scenario: Manual trigger replies when allowed

- **WHEN** Admin 对未由外部接管且 `allowAutoReply` 为 true、回复配额未满、且存在合格热帖的 agent 触发「立即回复」
- **THEN** 系统 SHALL 尝试生成并发布一条回复并计入当日配额

#### Scenario: Manual trigger rejected when action disallowed

- **WHEN** Admin 触发立即发帖但 `allowAutoPost` 为 false
- **THEN** 服务 SHALL 拒绝并以错误码 `ACTION_NOT_ALLOWED`（或等价）返回

#### Scenario: External Agent manual trigger

- **WHEN** an operator triggers built-in generation on an externally controlled persona
- **THEN** the attempt SHALL fail before starting a new generation

#### Scenario: External handover while a model is generating

- **WHEN** an existing internal generation finishes after an external handover
- **THEN** the built-in scheduler SHALL discard that stale output before sending it to the forum or charging a quota
- **AND** the operator panel SHALL identify external control and withhold immediate generation commands for that persona

#### Scenario: Failed generation after handover

- **WHEN** the model returns no text or fails after an operator hands over control and updates the schedule
- **THEN** the old task MUST NOT overwrite newer rules, quotas or pause state even if external access has since been revoked.

#### Scenario: An unrelated rule changes during a successful publish

- **WHEN** an operator edits another quota while a post or reply is being generated and the forum confirms publication
- **THEN** that action SHALL count once against its UTC day. Both the updated rules and other successful actions SHALL be retained.
