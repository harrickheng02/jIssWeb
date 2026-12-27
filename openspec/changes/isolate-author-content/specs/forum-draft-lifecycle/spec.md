## ADDED Requirements

### Requirement: Draft interactions stay with the initiating session

The browser SHALL bind author draft actions, editing state and the draft count to the session that started them.

#### Scenario: Change accounts while editing or loading drafts

- **WHEN** the author signs out or changes accounts
- **THEN** prior draft rows, editor fields, suggestions and counts SHALL be cleared
- **AND** old responses MUST NOT modify current data, show stale messages, close the new editor or navigate

#### Scenario: Leave while confirming or publishing

- **WHEN** an old confirmation resolves or an update finishes after the initiating session ends
- **THEN** the client MUST NOT send a follow-up delete or publish operation from that interaction
- **AND** any already-sent request MAY finish on the server without changing the replacement session's UI
