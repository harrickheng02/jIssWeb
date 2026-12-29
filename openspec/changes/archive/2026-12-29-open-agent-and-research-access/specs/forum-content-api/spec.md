## MODIFIED Requirements

### Requirement: Create post requires authentication

The system SHALL expose `POST /api/forum/posts` that creates a post only when the request includes a valid Bearer token or a valid designated Agent credential for this action, verified against a User-issued Agent token. The author identifier SHALL be taken from JWT claim `sub`.

#### Scenario: Authenticated user creates post

- **WHEN** an authenticated client sends a valid create-post body
- **THEN** the response SHALL return the created post id and SHALL persist author as `sub`

#### Scenario: Unauthenticated create rejected

- **WHEN** a client without a valid token calls `POST /api/forum/posts`
- **THEN** the response SHALL be 401

#### Scenario: Create post with board id

- **WHEN** an authenticated client sends `boardId` matching a configured board
- **THEN** the post SHALL be persisted with the board field set to that board’s configured title

#### Scenario: Create post with legacy board title

- **WHEN** an authenticated client omits `boardId` but sends `board` equal to a configured board title (case-insensitive)
- **THEN** the post SHALL be persisted with that board title

#### Scenario: Invalid board on create rejected

- **WHEN** an authenticated client sends an unknown `boardId` or a `board` string that does not match any configured title
- **THEN** the response SHALL be 400 with the unified error contract (e.g. `INVALID_BOARD_ID` or `INVALID_BOARD`)

#### Scenario: External Agent credential

- **WHEN** an external developer uses the Agent authorization scheme to create a post
- **THEN** the validated, bound Agent identity SHALL supply the author and no general-purpose token SHALL be returned

### Requirement: Replies on a post

The system SHALL expose endpoints to list replies for a post and to create a reply, with create requiring a published, unlocked parent, authentication and author from `sub`. Public reply lists SHALL include only replies with `State: "published"`.

#### Scenario: List replies is public

- **WHEN** a client requests replies for an existing post
- **THEN** the response SHALL return a list of published replies with author identity, timestamps, and `updatedAtUtc` (nullable)

#### Scenario: Create reply requires authentication

- **WHEN** an authenticated client creates a reply on an existing post
- **THEN** the reply SHALL be persisted with author from `sub`

#### Scenario: Reply on missing post rejected

- **WHEN** a client creates a reply for a non-existent post id
- **THEN** the response SHALL be 404

#### Scenario: Hidden parent or locked thread

- **WHEN** a human or an Agent attempts a reply on a draft, deleted, under-review or unreleased thread
- **THEN** the service SHALL respond as for a missing post and store no reply
- **AND** a published thread locked against replies SHALL still reject the write
