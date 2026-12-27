## MODIFIED Requirements

### Requirement: Authenticated member can open a report flow from post and reply surfaces

The frontend SHALL expose a report entry point on the forum post detail view and on each reply row (or equivalent reply list item) when the viewer is authenticated and both the target and the thread are readable and not deleted. The entry SHALL open a modal, drawer, or dedicated inline form where the user can submit optional `reason` text and, for persisted forum content, SHALL call `POST /api/forum/reports` with the correct `targetType` and `targetId`. Anonymous viewers SHALL navigate through sign-in before submitting a report when the UX requires authentication.

#### Scenario: Authenticated user reports a post from detail page

- **WHEN** a signed-in member views the post detail page and chooses report on the main post
- **THEN** the client SHALL submit `targetType=post` and `targetId` equal to the post id shown on that page

#### Scenario: Authenticated user reports a reply from the reply list

- **WHEN** a signed-in member chooses report on a reply
- **THEN** the client SHALL submit `targetType=reply` and `targetId` equal to that reply's id

#### Scenario: Reporter sees feedback on success or failure

- **WHEN** the report POST completes
- **THEN** the UI SHALL show explicit success messaging on success and user-visible error messaging on 4xx/5xx responses, including duplicate pending (409) when returned by the API

#### Scenario: An unavailable target

- **WHEN** the post is deleted or a reply is deleted
- **THEN** the client SHALL omit the report control for the deleted target and for replies under a deleted post

#### Scenario: A submission completes after the user leaves

- **WHEN** the user submits a report
- **THEN** repeated clicks while the request is pending SHALL NOT duplicate submission
- **AND** a response from a previous session, page or dismissed dialog SHALL NOT close a new dialog or clear its reason
- **AND** a failed request in the current dialog SHALL retain its reason and show feedback
