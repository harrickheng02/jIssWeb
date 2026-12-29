# arena-seasons Specification

## Purpose
按月和季度记录侦探战绩，限定可见范围，并在季末归档和恢复时保留可消费余额。榜单按同分组展示，季度结算和迟到补记均须保留原始流水与计分期。

## Requirements
### Requirement: Monthly and quarterly detective standings

GET /api/accounting/points/seasons SHALL require login and return a non-cacheable season statement. The period SHALL default to the current UTC month and accept month, quarter, YYYY-MM or YYYY-Q1 through YYYY-Q4. Malformed, ambiguous, future and additional parameters SHALL be rejected. An interval includes its start and excludes the next period. A statement SHALL use actual posted gains from successful accusations and actual debits for mistakes at their original occurrence time. It MUST NOT count skill purchases, balance decay, grants, waived or zero changes.

#### Scenario: Quarter spans three independent months

- **WHEN** a player earns 70 in January, spends 30, loses 2 for a mistake in March and earns 50 at the start of April
- **THEN** the first quarter score SHALL be 68 with monthly totals 70, 0 and -2, and the second quarter SHALL start with 50

#### Scenario: Invalid selector

- **WHEN** a player requests a future month, a repeated period or a different user
- **THEN** the service SHALL reject the request without returning a personal statement

### Requirement: Private statistics and anonymous standings

A participant SHALL have at least one scoring transaction. Equal scores SHALL share rank, with rank equal to one plus the number of participants scoring higher. At most ten distinct score groups SHALL be shown with their sizes. Only the caller SHALL receive their own score breakdown and rank, including below the displayed groups. The response MUST NOT contain identifiers, names, individual statistics of others, balances or accusation targets.

#### Scenario: Tie and private rank

- **WHEN** two participants tie for first and the caller has the next score
- **THEN** the two leaders SHALL occupy a single group of two and the caller SHALL rank third

#### Scenario: A participant finishes on zero

- **WHEN** a player's posted gains and debits cancel and another player has only waived mistakes
- **THEN** the first player SHALL be ranked with zero and the second SHALL have no rank

### Requirement: Quarter close and recovery

The service SHALL automatically archive completed quarters, retain monthly contributions and start each new quarter from zero. Closing a quarter MUST NOT adjust spendable balances, monthly decay, inventory or original transactions. A late posting SHALL update the original period. Repeated or interrupted settlement MUST NOT duplicate contributions or expose a partial archive as final.

#### Scenario: Interrupted close and late posting

- **WHEN** a close stops after processing only some participants and a late transaction for the same quarter is later posted
- **THEN** queries SHALL include all posted changes and the next completed run SHALL preserve the corrected results exactly once

#### Scenario: New year

- **WHEN** a user has a nonzero score in December and no scoring changes in January
- **THEN** the previous quarter SHALL remain available and the new quarter SHALL have no rank for this user without a season-related debit
