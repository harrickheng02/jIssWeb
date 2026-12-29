## MODIFIED Requirements

### Requirement: Three-tier disposition with conservative hide threshold

除下述两类交流提醒外，系统 SHALL 按 `verdict` 与 `confidence` 做三档处置：

1. **hide**：`confidence >= AutoHideConfidence` 且 `verdict ∈ AutoHideVerdicts` → 内容 `State` SHALL 为 `pending_review`，队列 `Status` SHALL 为 `pending`。
2. **flag**：`confidence >= FlagConfidence`（但未达 hide 条件）→ 内容 `State` SHALL 保持 `published`，队列 `Status` SHALL 为 `flagged`。
3. **pass**：其余情形 → 内容 `State` SHALL 为 `published`，SHALL NOT 入队。

`verdict` SHALL 限定为 `ok` / `spam` / `sexual` / `political` / `other` 之一，仅在启用交流提醒后额外识别 `personal_attack` 和 `heated_language`，其他值 SHALL 视为 `ok`。这两类 SHALL NOT 进入以上隐藏或标记队列，达到独立置信度阈值才可私下提醒。

#### Scenario: High-confidence spam is hidden

- **WHEN** 判定结果为 `verdict=spam` 且 `confidence=0.95`，`AutoHideConfidence=0.9` 且 `spam ∈ AutoHideVerdicts`
- **THEN** 内容 SHALL 以 `pending_review` 落库
- **AND** 队列 SHALL 产生一条 `status=pending` 条目

#### Scenario: Medium-confidence finding is flagged but visible

- **WHEN** 判定结果为 `verdict=spam` 且 `confidence=0.7`，`AutoHideConfidence=0.9`、`FlagConfidence=0.6`
- **THEN** 内容 SHALL 以 `published` 落库
- **AND** 队列 SHALL 产生一条 `status=flagged` 条目

#### Scenario: Verdict outside the hide list is only flagged

- **WHEN** 判定结果为 `verdict=other` 且 `confidence=0.99`，但 `other ∉ AutoHideVerdicts`
- **THEN** 内容 SHALL 以 `published` 落库
- **AND** 队列 SHALL 产生一条 `status=flagged` 条目

#### Scenario: Opt-in discussion reminder

- **WHEN** both automatic moderation and discussion reminders are enabled and the classifier reports a personal attack or heated language at or above the configured threshold, default 0.90
- **THEN** the content SHALL remain published, subject to the normal publication rules, and the author SHALL be eligible for a private reminder with no extra model call

#### Scenario: Separate duplicate detection

- **WHEN** a post receives a private reminder and independently matches the existing same-author duplicate check
- **THEN** the duplicate queue entry SHALL only describe the duplicate and omit the reminder category, model profile, and author reaction
- **AND** failure to queue a duplicate SHALL NOT cancel the private reminder

#### Scenario: Disabled, uncertain or private

- **WHEN** reminders are disabled, a result is malformed, missing, below threshold or over budget, or a preview is private
- **THEN** no reminder SHALL be sent and the existing handling of severe violations SHALL remain unchanged
