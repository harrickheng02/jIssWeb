## MODIFIED Requirements

### Requirement: Authenticated user can submit a forum report for a post or reply

The system SHALL expose `POST /api/forum/reports` for authenticated clients to create a report targeting either a forum post or a forum reply. The request body SHALL include `targetType` with value exactly `post` or `reply`, `targetId` identifying the persisted target, and MAY include `reason` as a short string. The system SHALL persist the reporter identity from JWT `sub`, the resolved board scope for authorization filtering, timestamps, and an initial report `status` of `pending`. A newly reported target and its parent thread SHALL NOT be deleted, unreleased or another author’s draft. Knowing an ID SHALL NOT confer access to read the target. The system SHALL reject unauthenticated callers with HTTP 401 and the uniform error envelope.

#### Scenario: Member submits report for existing post

- **WHEN** a client with a valid Bearer token calls `POST /api/forum/reports` with `targetType=post` and `targetId` equal to an eligible non-deleted post id
- **THEN** the response SHALL be successful
- **AND** a new report record SHALL exist with `status=pending` and `reporterSub` equal to the caller's `sub`

#### Scenario: Member submits report for existing reply

- **WHEN** a client with a valid Bearer token calls `POST /api/forum/reports` with `targetType=reply` and `targetId` equal to an eligible non-deleted reply id in an eligible, non-deleted thread
- **THEN** the response SHALL be successful
- **AND** a new report record SHALL exist with `status=pending` and correct target references

#### Scenario: Unauthenticated submit rejected

- **WHEN** a client without a valid Bearer token calls `POST /api/forum/reports`
- **THEN** the response SHALL be HTTP 401 with the uniform error envelope

#### Scenario: Missing or invalid target rejected

- **WHEN** an authenticated client calls `POST /api/forum/reports` for a deleted or unknown target
- **THEN** the response SHALL be HTTP 404 with the uniform error envelope

#### Scenario: Duplicate pending report rejected

- **WHEN** an authenticated client calls `POST /api/forum/reports` and a report already exists with the same `reporterSub`, `targetType`, `targetId`, and `status=pending`
- **THEN** the response SHALL be HTTP 409 with the uniform error envelope and a documented error code

#### Scenario: Private targets and deleted parents are unavailable for new reports

- **WHEN** a member submits a report on another author’s draft, on an unreleased thread or on a reply whose thread is deleted, unreleased or another author’s draft
- **THEN** the service SHALL return 404 with the existing missing-target error and SHALL NOT create a report
- **AND** visibility of a deleted target for audit or author access SHALL NOT grant an exception

#### Scenario: A known target becomes pending

- **WHEN** a member submits the ID of a pending post or a pending reply in an eligible thread
- **THEN** the report SHALL be accepted under the ordinary duplicate rules even if the caller can no longer read the content
- **AND** the receipt SHALL NOT include the target body or grant access to the content

## ADDED Requirements

### Requirement: Report visibility follows the actual target and a verifiable board

The service SHALL retain reports on ordinary content without inventing a board assignment, and SHALL exclude unreleased content from report actions.

#### Scenario: The title maps to several configured boards

- **WHEN** a member reports an existing post or reply on a board whose title matches multiple configured IDs
- **THEN** the system SHALL accept the report with the original title and an empty board ID, and only an administrator SHALL have access to this report
- **AND** an unknown board title SHALL continue to return 404

#### Scenario: An old report refers to an unreleased target

- **WHEN** an operator tries to use the report for moderation, warning, muting or evidence export
- **THEN** the request SHALL use the existing missing-report response for that operation
- **AND** it SHALL NOT call the sanction service, mutate content or generate moderation records or notifications
- **AND** an ordinary report referencing a purged target SHALL keep its existing evidence and missing-target behavior
