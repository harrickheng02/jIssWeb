## ADDED Requirements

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
