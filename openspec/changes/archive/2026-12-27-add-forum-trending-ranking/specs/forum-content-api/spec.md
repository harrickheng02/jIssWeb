## MODIFIED Requirements

### Requirement: Forum posts list optional popularity sort

For anonymous and authenticated GET /api/forum/posts requests, the system SHALL accept latest, hot and trending after trimming whitespace and ignoring case. A missing or blank sort SHALL select latest. Invalid values MUST be rejected even when search or featured ordering takes precedence. All modes SHALL retain the existing list DTO, pagination, published visibility, and board and tag filters.

#### Scenario: Default chronological ordering

- **WHEN** a client omits sort or uses latest, an empty string or whitespace on an ordinary list
- **THEN** results SHALL be ordered within each sticky group by creation time descending then ID ascending

#### Scenario: Hot ordering is deterministic

- **WHEN** a client selects hot on an ordinary list
- **THEN** results SHALL be ordered within each sticky group by likes, comments, views and creation time descending, then ID ascending

#### Scenario: Invalid sort rejected

- **WHEN** a nonblank sort differs from latest, hot and trending
- **THEN** the response SHALL be HTTP 400 with INVALID_SORT

#### Scenario: Reject an unsupported pagination offset

- **WHEN** the requested zero-based offset exceeds 2147483647
- **THEN** the response SHALL be HTTP 400 with INVALID_PAGINATION

#### Scenario: Hot sort combines with board filter

- **WHEN** a client selects hot and a valid board
- **THEN** hot ordering SHALL apply only to matching posts in that board

#### Scenario: Keyword search ignores sort parameter

- **WHEN** a valid keyword is supplied with any supported sort, including on a featured feed
- **THEN** results SHALL follow forum-post-search ordering regardless of sticky status and sort

### Requirement: Sticky posts are ordered first on non-search lists
For ordinary lists without keyword search or featured=true, the system SHALL order sticky posts before non-sticky posts, while preserving the existing secondary ordering rule within each group.

#### Scenario: Latest list groups sticky posts first
- **WHEN** a client requests `GET /api/forum/posts` with neither `q` nor `featured=true`, and with `sort` omitted or `sort=latest`
- **THEN** the response SHALL order results by `isSticky` descending first
- **AND** within the sticky group and within the non-sticky group, the response SHALL follow the existing latest ordering semantics from the base forum content API contract

#### Scenario: Hot list groups sticky posts first
- **WHEN** a client requests `GET /api/forum/posts` with neither `q` nor `featured=true`, and with `sort=hot`
- **THEN** the response SHALL order results by `isSticky` descending first
- **AND** within the sticky group and within the non-sticky group, the response SHALL follow the hot ordering semantics defined by the base forum content API contract

#### Scenario: Keyword search ordering is unchanged
- **WHEN** a client requests `GET /api/forum/posts` with a valid non-empty keyword query `q` per `openspec/specs/forum-post-search/spec.md`
- **THEN** the response SHALL follow the **Search result ordering** requirement in that spec (recency-first; `isSticky` for display only)
- **AND** the sticky status field SHALL be returned for display without changing search ordering

## ADDED Requirements

### Requirement: Configurable trending ranking

An ordinary list with sort=trending SHALL group sticky posts first. Within groups it SHALL rank by descending (1 + weighted likes + weighted comments + weighted views) multiplied by a factor halving for every configured half-life elapsed since creation. Missing or negative counts SHALL contribute zero. Ties SHALL use creation time descending then ID ascending before pagination. Default weights SHALL be 3, 2, 0.01 respectively with a 24-hour half-life.

#### Scenario: Recent engagement outranks stale popularity

- **WHEN** a new post has one like and an older one in the same group has two likes and is 48 hours older
- **THEN** with the default weights trending SHALL place the new post first while hot places the older post first

#### Scenario: Configured weights and half-life

- **WHEN** operators configure weights in [0,100] with at least one positive weight and a half-life in [1,720] hours
- **THEN** the settings SHALL affect trending only
- **AND** invalid configurations MUST prevent startup

#### Scenario: Filtered public pagination

- **WHEN** a client requests consecutive trending pages on a board and tag with unchanged data
- **THEN** the items and total SHALL exclude drafts, deleted posts, pending reviews and all posts outside those filters
- **AND** tied items SHALL appear once across consecutive pages

#### Scenario: Ranking exceeds database execution budget

- **WHEN** trending exceeds the database execution time limit
- **THEN** the response SHALL be HTTP 503 with TRENDING_TIMEOUT
