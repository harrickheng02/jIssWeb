## MODIFIED Requirements

### Requirement: Author permanent hard-delete of zero-engagement self-deleted post

The system SHALL expose `DELETE /api/forum/posts/{postId}/permanent` allowing the author to permanently hard-delete a post they previously self-deleted, provided the post has zero engagement (likes, comments, and favorites all equal 0). This gives users a way to fully erase low-traffic content for privacy. The endpoint SHALL cascade-delete associated replies, likes, favorites, and post-linked notifications. For a private discussion reminder the system SHALL remove all original post and reply identifiers and links while retaining the independent, text-free feedback and review record. Private result notices SHALL refer only to the reminder.

#### Scenario: Author permanently deletes zero-engagement self-deleted post

- **WHEN** an authenticated client whose `sub` matches `AuthorSubId` AND `DeletedBySub`, the post `State` is `"deleted"`, and likes/comments/favorites are all 0
- **THEN** the response SHALL be 200 and the post SHALL be permanently removed from the database

#### Scenario: Permanent delete rejected when post has engagement

- **WHEN** the post has one or more likes, comments, or favorites
- **THEN** the response SHALL be 400 with error code `HAS_ENGAGEMENT`

#### Scenario: Permanent delete rejected when post was moderator-deleted

- **WHEN** `DeletedBySub` does NOT match `AuthorSubId` (i.e., deleted by a moderator)
- **THEN** the response SHALL be 403 with error code `FORBIDDEN`

#### Scenario: The author has an open request

- **WHEN** a qualifying post is permanently erased after a review request
- **THEN** the source content and ordinary notifications SHALL be removed, and the detached review SHALL still allow withdrawal but not uphold

### Requirement: Automated hard-delete cleanup

The system SHALL run a background service (`DraftCleanupBackgroundService`) that periodically hard-deletes posts and replies whose `State` is `"deleted"` and whose `DeletedAtUtc` is older than the configured retention period. The retention period SHALL be configurable via `Forum:SoftDelete:RetentionDays` (default 30 days). The cleanup SHALL also cascade-delete associated likes, favorites, and post-linked notifications for cleaned-up posts. For a private discussion reminder the system SHALL remove all original post and reply identifiers and links while retaining the independent, text-free feedback and review record. Private result notices SHALL refer only to the reminder.

#### Scenario: Soft-deleted post hard-deleted after retention period

- **WHEN** a post has `State: "deleted"` and `DeletedAtUtc` is older than `RetentionDays`
- **THEN** the background service SHALL permanently remove the post document and its associated replies, likes, favorites, and post-linked notifications from the database

#### Scenario: Recently soft-deleted post preserved

- **WHEN** a post has `State: "deleted"` and `DeletedAtUtc` is within the retention window
- **THEN** the background service SHALL NOT remove the post

#### Scenario: Posts with open reports not cleaned up

- **WHEN** a soft-deleted post has at least one associated report with `state: "open"`
- **THEN** the background service SHALL skip that post and log a warning, preserving it until the report is resolved

#### Scenario: A reply or its parent is purged during a decision

- **WHEN** retention removes a reply or the containing post while decision delivery is pending
- **THEN** the original content references SHALL be removed and the service SHALL still complete the private outcome and audit without recreating an association to erased text

#### Scenario: The author requests a review during permanent cleanup

- **WHEN** a retried reminder is inserted and a review is accepted during deletion of ordinary notifications
- **THEN** cleanup SHALL retain the private request and detach the removed source, including its title and identifiers.
