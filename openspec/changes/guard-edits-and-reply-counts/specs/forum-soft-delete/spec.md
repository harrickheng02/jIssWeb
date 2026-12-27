## MODIFIED Requirements

### Requirement: Author self-delete reply (soft delete)

The system SHALL expose `DELETE /api/forum/posts/{postId}/replies/{replyId}` for authenticated clients to soft-delete their own reply. Only the JWT `sub` matching the reply's `AuthorSubId` MAY perform this operation. The reply `State` SHALL be set to `"deleted"`, `DeletedAtUtc` and `DeletedBySub` SHALL be recorded, and the parent post `CommentCount` SHALL be decremented once only if the removed reply was public, without going below zero.

#### Scenario: Author self-deletes own reply

- **WHEN** an authenticated client whose `sub` matches the reply's `AuthorSubId` sends DELETE
- **THEN** the response SHALL be 200 and the reply SHALL no longer appear in `GET /api/forum/posts/{postId}/replies`

#### Scenario: Non-author reply self-delete rejected

- **WHEN** an authenticated client without moderation privileges whose `sub` does NOT match the reply's `AuthorSubId` sends DELETE
- **THEN** the response SHALL be 403 with error code `FORBIDDEN`

#### Scenario: Author removes a pending reply

- **WHEN** an author removes a pending reply on a post with other public replies
- **THEN** the response SHALL be 200 and the public comment count SHALL remain unchanged

### Requirement: Moderator reply delete is soft delete

When a moderator deletes a reply via the moderation API, the system SHALL set the reply's `State` to `"deleted"` and record `DeletedAtUtc` and `DeletedBySub`. Soft-deleted replies SHALL NOT appear in `GET /api/forum/posts/{postId}/replies`.

#### Scenario: Soft-deleted reply hidden from public reply list

- **WHEN** a reply's `State` is `"deleted"`
- **THEN** `GET /api/forum/posts/{postId}/replies` SHALL NOT include that reply

#### Scenario: Only a public reply contributes to the count

- **WHEN** a reply is soft-deleted
- **THEN** the parent post's `CommentCount` SHALL be decremented once only when the removed version was public and the count was positive

#### Scenario: Repeated or concurrent deletion

- **WHEN** one authorized author or moderator has already removed the reply
- **THEN** a later deletion SHALL return 404 with no second decrement or second moderation audit

#### Scenario: Pending counter adjustment

- **WHEN** an authorized owner or moderator deletes a reply with a pending review counter adjustment
- **THEN** the service SHALL refuse the change with 409 `TARGET_BUSY` until the adjustment is settled
