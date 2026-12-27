## ADDED Requirements

### Requirement: Moderation audit views keep the latest query authoritative

The global moderation audit feed and each post audit panel SHALL independently display the rows, total count, error and loading state of their latest query. An earlier query completing after a new query starts MUST NOT change that state.

#### Scenario: Earlier response follows a newer result

- **WHEN** a moderator changes filters or page while the previous query is pending, and the new query completes first
- **THEN** a later success or failure of the previous query SHALL preserve the new rows and total, empty state or error as applicable

#### Scenario: Earlier query finishes during the current query

- **WHEN** an earlier query finishes while the latest query is pending
- **THEN** the latest query SHALL remain in the loading state until it completes

#### Scenario: A post audit session ends

- **WHEN** a moderator closes the audit drawer or switches to a different post while a query is pending
- **THEN** the old query SHALL NOT populate the next drawer session or alter its loading or error state

#### Scenario: Stale page controls during a filter change

- **WHEN** a moderator changes the filter of a paginated query
- **THEN** old page controls SHALL NOT allow paging until the current result is available
