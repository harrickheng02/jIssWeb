## ADDED Requirements

### Requirement: Local posts follow the active author session

The forum home feed and editor SHALL scope local-only posts to the current author throughout an account change.

#### Scenario: Leave a session with merged posts

- **WHEN** a member signs out or switches accounts while viewing merged local and public posts
- **THEN** the old author's items SHALL disappear before the replacement feed completes
- **AND** previous results MUST NOT replace the new feed, remove the original stored items or change server totals

#### Scenario: A local post creation finishes in another session

- **WHEN** a pending local-only response arrives after the author session ends
- **THEN** it MUST NOT store the submitted content in either account, affect the current editor or navigate away

#### Scenario: Same author renews credentials

- **WHEN** an access token renews without changing the session
- **THEN** the editor SHALL keep its content and a valid local-only response SHALL use the submitted values
