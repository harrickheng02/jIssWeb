## ADDED Requirements

### Requirement: Unreleased confessions are absent from forum operations

The forum SHALL keep a post in `arena_pending` private until its reveal service publishes it. This applies to visitors, authors, members, moderators and administrators.

#### Scenario: Direct access before release

- **WHEN** a caller reads the unreleased thread or its replies, edits or deletes it, interacts with it, reports it or uses a moderation action on it
- **THEN** the ordinary thread endpoints SHALL behave as if the post did not exist and SHALL NOT alter the post, replies, counters, relations or audit
- **AND** the thread audit SHALL use each role's existing missing-target response even if older audit rows exist

#### Scenario: Historical references and pagination

- **WHEN** the caller lists personal replies or favorites, review items, reports or audit items, or exports evidence or CSV
- **THEN** records linked to an unreleased post or its replies SHALL be excluded before counting, pagination and export
- **AND** a review operation on such a reply SHALL return 409 `TARGET_UNAVAILABLE` with no content change
- **AND** valid history for missing ordinary posts and reports SHALL remain accessible under existing permissions

#### Scenario: After publication

- **WHEN** the reveal service moves the post to `published`
- **THEN** the normal post, reply, browsing and moderation rules SHALL apply
