## ADDED Requirements

### Requirement: Operator decisions on private reminders

The audit feed SHALL support reminder.uphold and reminder.withdraw for manual decisions, with action filters, board scope, actor, original decision time and thread context. Automatic classification and author reactions MUST NOT become general audit feed entries. Decision records MUST NOT expose raw model output, private reactions or message text.

#### Scenario: Interrupted audit

- **WHEN** an operator's decision is saved but the audit or result notification is interrupted
- **THEN** a retry SHALL finish the outstanding effects once using the original actor, decision and timestamp
