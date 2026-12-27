## ADDED Requirements

### Requirement: Edit moderation preserves the latest accepted version

The service SHALL classify post and reply edits before making the new text visible, including edits to pending content. A draft follows its separate publishing path.

#### Scenario: A newer edit or deletion wins while the classifier is running

- **WHEN** another edit or deletion changes the target before the original edit can commit
- **THEN** the older edit SHALL return 409 `CONTENT_CHANGED` without replacing text, changing visibility or submitting a queue entry

#### Scenario: An edit affects review visibility

- **WHEN** a public reply edit is moved to pending review
- **THEN** it SHALL cease contributing to the public count exactly once
- **AND** an edit to an already pending post or reply SHALL NOT publish it
- **AND** editing a reply with an unsettled review counter SHALL return 409 `TARGET_BUSY` after validating the caller's access

#### Scenario: The queue cannot be written

- **WHEN** submission to the queue fails after the edited version was saved
- **THEN** the normal fail-open policy SHALL restore public visibility and the corresponding count only for a previously public version newly hidden by this edit
- **AND** it SHALL NOT undo a newer edit, deletion or moderation decision or release previously pending content

### Requirement: Editing controls preserve user input and distinguish pending replies

The client SHALL keep failed edits available and distinguish the operator's currently visible replies from the public count.

#### Scenario: Updating a reply conflicts

- **WHEN** an active edit receives an application error or a competing operation completes after a session change
- **THEN** the active user's failed edit SHALL preserve the entered text and surface the error, and obsolete actions SHALL NOT overwrite or notify a new session

#### Scenario: The viewer sees a private reply

- **WHEN** a viewer is entitled to see a pending reply
- **THEN** the client SHALL label it as pending and only change the remote post's public comment count for known public visibility changes
