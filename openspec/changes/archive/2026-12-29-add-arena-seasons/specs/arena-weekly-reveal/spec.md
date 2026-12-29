## ADDED Requirements

### Requirement: Weekly publication precedes points settlement

Accounting SHALL wait for a completed weekly reveal with a publication time before applying associated accusation events. It MUST NOT consume a shield, change a balance or expose a score for an unpublished event. Recovery SHALL preserve the claimed order and original event time. Source identifiers are pagination keys, not commit timestamps.

#### Scenario: Event persisted before publication

- **WHEN** a weekly batch is missing, unfinished, or lacks a publication time
- **THEN** its events SHALL remain pending and later events SHALL NOT skip over them

#### Scenario: Retry after publication

- **WHEN** the weekly batch becomes public and the accounting worker runs multiple times
- **THEN** eligible events SHALL settle once in original order and previous public results SHALL remain available

#### Scenario: Out-of-order commit and pending delivery

- **WHEN** an earlier source ID is inserted after a later page was consumed, or a completed job still has a delivery list
- **THEN** the worker SHALL finish the claimed page, recheck earlier IDs and settle each eligible event once at its original time. No provisional event may change a balance or redeem a shield.

#### Scenario: Backfill finds a blocked event

- **WHEN** a review page includes an unprocessed event whose release is unverified
- **THEN** the consumer SHALL persist the unresolved suffix before advancing, finish only the verified prefix, and resume the suffix before claiming later events even after a restart.

#### Scenario: Legacy completion has no delivery timestamp

- **WHEN** an older reveal has a publication timestamp but lacks proof that delivery finished
- **THEN** Accounting SHALL defer balance, shield and AIQI changes until Model confirms delivery. Previously completed receipts MUST remain final.
- **AND** Model SHALL preserve the publication time, withhold confirmation while any linked confession remains private or any notice is pending, and only resume delivery with verified evidence.

### Requirement: Resume interrupted weekly publication

An interrupted weekly reveal SHALL be recoverable under the existing scheduler switch. A retry SHALL preserve the original decisions, recipients, bounty amounts, post identities and scoring time. A conflicting event MUST NOT be accepted as a duplicate. An orphan event MUST NOT be unlocked with a completed week, and a notice MUST NOT be released for an unavailable or reassigned post. Recovery logs MUST NOT contain private identities or upstream response text. Only the current owner MAY commit a publication. Public identity, achievements and released notifications MUST NOT be visible before publication.

#### Scenario: Interruption after settlement

- **WHEN** the process stops after saving the settled state and the bounty or source accusations change before the first private write
- **THEN** settlement SHALL use the recipients and amounts saved with the settled state

#### Scenario: Process stops before publication

- **WHEN** an active worker stops after writing private results and its claim expires
- **THEN** a subsequent worker SHALL resume the same week exactly once without duplicating posts, notifications or points and the previous worker MUST NOT roll back progress

#### Scenario: Interrupt after publication

- **WHEN** a completed batch still has unpublished posts or undelivered rewards
- **THEN** a retry SHALL finish the missing work without replacing the publication time, altering already delivered notices or creating another settlement

#### Scenario: Restart before Friday publication

- **WHEN** the scheduler starts before the configured Friday reveal
- **THEN** it SHALL only catch up weeks whose scheduled reveal has already fallen due

#### Scenario: A retry crosses a quarter boundary

- **WHEN** an interrupted week finishes in a later quarter
- **THEN** its rewards SHALL use the original batch creation time and existing events SHALL retain their original timestamps

#### Scenario: Neither confession passes the required checks

- **WHEN** a generated confession and the static fallback are both blocked
- **THEN** the batch SHALL retain the original participants and amounts privately for the next scheduled reveal, without posting provisional points, marking the batch complete or releasing identities

#### Scenario: An existing reward or notice conflicts with the frozen batch

- **WHEN** a replay finds a different amount for an existing event or a different recipient on a pending notice
- **THEN** the service MUST NOT publish the conflicting reward or release the mismatched notice, and a later retry SHALL be possible after reconciliation

#### Scenario: Legacy work lacks a trusted link

- **WHEN** a prior release left a reward with no corresponding post or a notification with the wrong recipient
- **THEN** recovery MUST NOT generate a replacement confession or deliver an unverified notice

#### Scenario: Eligibility is fixed at settlement

- **WHEN** delivery resumes after the bounty state changed or the target was archived or removed
- **THEN** the service SHALL use the original badge eligibility and MUST confirm elimination of that target before releasing its confession or rewards. An unavailable target SHALL leave delivery pending.
