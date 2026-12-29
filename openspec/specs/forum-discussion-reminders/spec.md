# forum-discussion-reminders Specification

## Purpose
为已发布内容提供私下交流提醒、作者反馈和按权限复核与撤销的流程，提醒不计入账号处罚。运营人员只能处理管辖板块内的提醒，切换会话后隔离旧记录。

## Requirements
### Requirement: Private reminders for published content

Only the author of a successfully published post, reply, published draft, public inquiry or changed public text SHALL receive a discussion reminder for an eligible decision. It MUST NOT create an account sanction, hide content, change points or display a public label. Issuance SHALL retain the decision time, category and confidence for authorized review. Retries MUST NOT duplicate the reminder.

#### Scenario: Publication loses a race or stays private

- **WHEN** a writer loses an edit or draft publication race, the text is unchanged, or the final content is not public
- **THEN** the operation SHALL NOT send a reminder

#### Scenario: Delivery fails after the write

- **WHEN** a public version qualifies but the notification is temporarily unavailable
- **THEN** publication SHALL succeed and a retry SHALL deliver the reminder at most once for the still current public version

#### Scenario: Delivery acknowledged

- **WHEN** the private inbox has durably received a reminder
- **THEN** the source post or reply SHALL keep only the opaque version association and delivery state, without classification details

#### Scenario: Content disappears during reminder insertion

- **WHEN** erasure or another revision intervenes between reading the ticket and confirming delivery
- **THEN** the worker SHALL compensate a newly inserted stale reminder without restoring an erased identifier or discarding an existing review or decision.

### Requirement: Author feedback and reconsideration

Only the signed-in recipient SHALL be able to submit feedback through POST /api/forum/reminders/{id}/feedback or request review through POST /api/forum/reminders/{id}/request-review. Feedback SHALL be helpful or unhelpful and review reasons SHALL be context, quotation or disagree. The service SHALL record the decision and reaction timestamps, preserve the original read time, reject invalid input and return no other author's record.

#### Scenario: Feedback does not prevent review

- **WHEN** an author gives feedback on an active reminder and later requests review
- **THEN** the reminder SHALL retain the feedback and show a pending review, without submitting the review twice on retry

#### Scenario: Another account or a stale action

- **WHEN** another account submits a reaction or the current state disallows a change
- **THEN** the service SHALL conceal unrelated records and SHALL NOT overwrite existing reactions or decisions

#### Scenario: New reminders are disabled

- **WHEN** the operator disables reminders after a message was issued
- **THEN** the original recipient SHALL retain feedback, reconsideration and result access, and the operator SHALL retain withdrawal rights

### Requirement: Scoped review and withdrawal

GET /api/mod/reminders SHALL require moderator access, enforce board scope before filtering totals and pagination, and support requested, active, upheld, withdrawn and all. Operators SHALL be able to uphold requested reminders through POST /api/mod/reminders/{id}/uphold and withdraw any outstanding reminder through POST /api/mod/reminders/{id}/withdraw. A stale expected status MUST NOT replace another decision. Changed or unavailable text MUST NOT be used to uphold the prior version. Outcomes SHALL be private and retryable.

#### Scenario: Competing operators and out-of-scope boards

- **WHEN** operators submit opposing decisions for the same pending request
- **THEN** one decision SHALL succeed and the other SHALL see a conflict, and out-of-scope users SHALL have no access to the record

#### Scenario: Changed text

- **WHEN** the original version has changed or become inaccessible
- **THEN** the operator SHALL be able to withdraw the reminder without treating new or private text as the original evidence

#### Scenario: Withdrawal after review

- **WHEN** an operator withdraws an upheld reminder
- **THEN** both decisions SHALL remain attributable and the recipient SHALL see the updated result even after a delivery retry

### Requirement: Operator workspace

The moderation workspace SHALL expose the status, matching public text, decision category, feedback, review reason and appropriate actions. Changing filters or sessions MUST NOT display a previous result as current.

#### Scenario: A review row disappears

- **WHEN** a decision empties the current page or another operator already acted
- **THEN** the list SHALL reload within current scope and recover the last available page without silently reporting another operator's decision as this operator's own

#### Scenario: A role or board grant changes during renewal

- **WHEN** the same account receives a refreshed access token with a different moderator role or board scope
- **THEN** the workspace SHALL clear the prior list, reject late responses for the old scope and reload only within the new grant

#### Scenario: Withdrawal while a filter is still loading

- **WHEN** the operator changes filters during withdrawal and an earlier read remains in flight
- **THEN** the client SHALL reject the stale snapshot and reload the current selection.
