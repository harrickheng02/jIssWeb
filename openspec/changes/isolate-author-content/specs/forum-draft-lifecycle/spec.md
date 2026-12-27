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

### Requirement: Draft editing and list actions remain consistent

The drafts page SHALL keep each draft's pending edit, publish and delete operations consistent within a session.

#### Scenario: A pending write and a second action on the same draft

- **WHEN** the user starts a publish or delete confirmation or submits an editor write
- **THEN** the page SHALL prevent another conflicting operation on that draft
- **AND** while an editor write is pending its fields and close controls SHALL be disabled, with retry available after a failure

#### Scenario: Superseded requests and navigation

- **WHEN** a newer list, detail or tag query supersedes an old one, the draft is deleted or the editor page is left
- **THEN** an older result MUST NOT restore stale content, steal navigation, start a new write or release another operation's lock
- **AND** a row operation MUST NOT interrupt editing of another draft

#### Scenario: Last item on the final page is removed

- **WHEN** a reload returns an empty page beyond the last valid page and other drafts remain
- **THEN** the page SHALL request the last valid page once and show the correct page number

#### Scenario: Original board is not available

- **WHEN** the board catalog cannot be loaded or no longer contains the draft's board
- **THEN** the editor SHALL retain the content and allow a retry or an explicit board choice before submission
- **AND** it MUST NOT move the draft to a guessed board
