## ADDED Requirements

### Requirement: A review decision is scoped and final

The service SHALL apply the same moderator board scope to review queue counts, pages and decisions. Each queue row SHALL have one final outcome, one deciding actor and one corresponding audit record.

#### Scenario: Historical board names are ambiguous

- **WHEN** a stored board value matches the ID or title of multiple configured boards
- **THEN** a moderator SHALL have to cover all candidate boards to list or decide that record
- **AND** the queue SHALL apply the filter before counting and pagination, return 403 for an out-of-scope decision even on handled rows, and preserve unrestricted administrator access

#### Scenario: Stable pagination for simultaneous submissions

- **WHEN** several records have the same creation timestamp
- **THEN** the service SHALL break ties by descending queue ID before applying pagination
- **AND** an offset outside the supported integer range SHALL return 400 with `INVALID_PAGINATION`

#### Scenario: Two moderators decide one item

- **WHEN** decisions overlap on the same row
- **THEN** exactly one SHALL succeed and the other SHALL return HTTP 409 with `ALREADY_HANDLED`
- **AND** the stored decision, target state and audit SHALL agree on the result and actor

#### Scenario: Resume interrupted work

- **WHEN** a recorded decision is interrupted before it is complete
- **THEN** a later authorized retry of the same decision SHALL be able to complete it after the retry deadline
- **AND** the retry MUST NOT change the actor or result, create a duplicate audit or count the same reply twice

#### Scenario: Another classifier flags the same reply

- **WHEN** a decision has changed reply visibility and its counter adjustment is still pending
- **THEN** another source deciding the same reply SHALL return 409 with `TARGET_BUSY` and leave the original decision intact
- **AND** the other queue row SHALL be available for review once the first change has completed

#### Scenario: Edited content after an interruption

- **WHEN** a retry would apply a decision to content updated after the original decision and has no proof of a completed write
- **THEN** the service SHALL release that claim, return 409 with `TARGET_UNAVAILABLE` and leave the newer version for fresh review

#### Scenario: Review changes reply visibility

- **WHEN** an operator reviews a reply
- **THEN** moving from pending review to published SHALL add one comment to its parent, and removing a published reply SHALL subtract one without going below zero
- **AND** unchanged visibility MUST NOT affect the count, regardless of the original queue classification
- **AND** approval MUST NOT restore deleted or otherwise private content

#### Scenario: Record the review board for audit

- **WHEN** the queue value uniquely resolves to a configured board by ID or title
- **THEN** the audit SHALL include the canonical board ID and title for scoped queries and exports
- **AND** ambiguous and unknown values MUST NOT be represented as verified board IDs

### Requirement: Review controls keep the current operator context

The moderation review screen SHALL apply responses to their originating operator and active query, and support explicit refresh and recovery of interrupted decisions.

#### Scenario: Change page, filter or operator

- **WHEN** a second query supersedes the first or the operator changes
- **THEN** an old response or confirmation MUST NOT restore previous content, overwrite loading or error state or submit a stale action
- **AND** when the last page disappears, the client SHALL perform at most one corrective request

#### Scenario: Conflicting or interrupted decisions

- **WHEN** a decision is being confirmed or submitted
- **THEN** conflicting operations on that row SHALL be unavailable and a server conflict SHALL refresh the active list
- **AND** an interrupted item SHALL expose the original decision and retry time, offer a retry of that decision only, and keep the server responsible for the deadline
