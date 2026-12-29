## ADDED Requirements

### Requirement: Authorized weekly CSV

GET /api/report/research/weekly.csv SHALL deliver a non-cacheable UTF-8 CSV attachment only to a signed-in human with a current individual approval. The service MUST check that approval before reading and again before releasing the result. A revocation or replacement SHALL invalidate subsequent downloads without waiting for another login.

#### Scenario: No automatic permissions

- **WHEN** a caller is anonymous, an Agent, pending, revoked or an administrator without an explicit grant
- **THEN** the service SHALL refuse the download with no rows, counts or file

#### Scenario: Bounded calendar range

- **WHEN** the request omits both bounds
- **THEN** the range SHALL be the last twelve complete Shanghai calendar weeks
- **AND** the only optional filters SHALL be a pair of inclusive Monday dates named from and to in yyyy-MM-dd format covering at most 52 complete weeks

#### Scenario: No additional dimensions

- **WHEN** a caller supplies other filters, repeated, incomplete, reversed, invalid, current or excessive dates
- **THEN** the service SHALL refuse the range rather than allow a finer data slice

### Requirement: Aggregate disclosure controls

Each row SHALL cover a single completed weekly settlement with a publication time no later than the request and no outstanding deliveries. Only settled hit and miss decisions SHALL count. The CSV MUST contain only week start, distinct participants, distinct targets, settled decision count and optionally the two outcome counts, in chronological order. It MUST NOT expose content, individual identifiers, exact times, individual rewards or unreleased activity.

#### Scenario: Small cohorts or unpublished settlements

- **WHEN** fewer than five different participants or five different targets contributed in a week, or the release is incomplete
- **THEN** no row or suppressed count SHALL be published for that week
- **AND** an empty result SHALL be indistinguishable from suppression and contain just the header

#### Scenario: Interrupted release

- **WHEN** a completed job has a publication time but still carries its temporary delivery list
- **THEN** the export SHALL omit that week until release finishes and the list is removed
- **AND** a subsequent download SHALL include the week only if the disclosure thresholds are met

#### Scenario: Complement suppression

- **WHEN** either the hit or miss group has fewer than five distinct participants or five distinct targets
- **THEN** both detailed counts SHALL be blank so the smaller count cannot be derived by subtraction

#### Scenario: Large settled cohorts

- **WHEN** both groups meet both thresholds
- **THEN** the service SHALL report both outcome counts and count participants and targets distinctly across the entire week

#### Scenario: Unresolved accounts and older unfinished batches

- **WHEN** a settled row contains an unknown participant or target, or a legacy job still has a private confession or unreleased notification
- **THEN** the export SHALL omit unresolved decisions from both distinct-account and outcome counts. An unfinished week SHALL remain absent until released.
