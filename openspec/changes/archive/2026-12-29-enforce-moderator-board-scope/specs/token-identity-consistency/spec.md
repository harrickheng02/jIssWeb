## ADDED Requirements

### Requirement: Moderator board scope has one authoritative source

The user service SHALL issue a board scope for each moderator, including an empty JSON list for a moderator without an assigned list. A non-empty valid moderator claim SHALL be the sole source of board IDs for moderation. Authorization MUST NOT extend it with the resource server roster.

#### Scenario: Validate the role before resolving moderator access

- **WHEN** a validated token contains a forum role
- **THEN** the role SHALL be exactly one string equal to `member`, `moderator` or `admin`
- **AND** a role array, null, blank or noncanonical value SHALL be rejected with HTTP 401 on protected endpoints, while an absent role retains the legacy member default

#### Scenario: Different scopes in the token and local roster

- **WHEN** an authenticated moderator has a non-empty token scope that differs from the server roster
- **THEN** board-scoped moderation writes, audit queries and exports SHALL use only the token scope
- **AND** an out-of-scope board filter or moderator-only write SHALL be forbidden

#### Scenario: Fallback for an omitted or empty list

- **WHEN** the authenticated moderator has a legacy token with no scope field or an actual empty list
- **THEN** Model SHALL use a configured moderator roster assignment if available
- **AND** the existing unscoped global moderator behavior SHALL remain available when no assignment exists

#### Scenario: Validate the whole scope

- **WHEN** a moderator presents a board scope in the current JSON string encoding or as a native JSON array
- **THEN** the shared authentication layer SHALL normalize valid arrays into a single JSON list for downstream readers
- **AND** a malformed list, wrong type or any null, non-string or blank element SHALL result in HTTP 401 on protected endpoints without roster fallback
