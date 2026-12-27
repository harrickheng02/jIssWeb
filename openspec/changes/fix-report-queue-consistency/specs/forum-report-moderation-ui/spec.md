## ADDED Requirements

### Requirement: Report queue reflects the current query and confirmed post state

The report queue SHALL show only the result of the latest requested status and page. An obsolete response MUST NOT replace its rows or total, show a stale error or end loading for the current request. Governance controls SHALL reflect confirmed changes for the same post without changing other posts.

#### Scenario: A moderator changes status while another page is loading

- **WHEN** a moderator changes the status filter from a later page
- **THEN** the queue SHALL request page one once with the selected filter
- **AND** an earlier response SHALL NOT change the latest result, including an empty result

#### Scenario: A report is refreshed

- **WHEN** a moderator refreshes the list by acknowledging or updating a report
- **THEN** the queue SHALL refresh the expanded preview if the report remains visible and clear the selection otherwise
- **AND** late preview responses from the previous list SHALL NOT replace the current preview

#### Scenario: Multiple reports target the same post

- **WHEN** a moderator successfully toggles sticky, featured or reply lock from a report
- **THEN** reopening that report or another report about the same post SHALL reflect the confirmed state
- **AND** a failed action SHALL NOT apply its requested state, and unrelated posts SHALL remain unchanged
