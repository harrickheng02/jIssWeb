## ADDED Requirements

### Requirement: Private previews and scoped reads

The service SHALL apply content classification to private confession previews without submitting identifiable preview records to ordinary moderation or duplicate detection.

#### Scenario: Classify an unreleased confession

- **WHEN** an enabled classifier returns a high-confidence hide decision, a flagged decision or a clean result for the preview
- **THEN** the hide decision SHALL still select the safe fallback and the other decisions SHALL retain the generated text
- **AND** no temporary review record or duplicate fingerprint SHALL be written
- **AND** known historical placeholders SHALL be excluded using the complete original identity pattern, preserving unrelated IDs with similar prefixes

#### Scenario: Pending items on another board

- **WHEN** an out-of-scope moderator requests another author's pending thread, deleted post or pending reply
- **THEN** the request SHALL NOT obtain any additional visibility from moderator status
- **AND** ordinary authorship rights and authorized board or administrator access SHALL be preserved

#### Scenario: Several boards have the same title

- **WHEN** a stored thread title for a board matches more than one configured board ID
- **THEN** a moderator SHALL require access to all matching boards for permissions derived from that title
- **AND** the title MUST NOT resolve to a guessed canonical board ID
