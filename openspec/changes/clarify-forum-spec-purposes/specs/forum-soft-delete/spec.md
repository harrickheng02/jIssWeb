## Purpose

规定作者与版主删除帖子及回复时的权限和软删除行为，说明作者永久删除零互动帖子的条件、后台定时清理策略，以及旧数据状态字段的迁移方式。

## MODIFIED Requirements

### Requirement: Moderator post delete is soft delete

When a moderator deletes a post via the moderation API, the system SHALL set the post's `State` to `"deleted"` and record `DeletedAtUtc` and `DeletedBySub`, rather than removing the document from the database. The post SHALL NOT appear in any public-facing endpoint after soft deletion. Moderators and administrators SHALL see the full post content with a clear `State: "deleted"` indicator via moderation endpoints.

#### Scenario: Soft-deleted post hidden from public list

- **WHEN** a post's `State` is `"deleted"`
- **THEN** `GET /api/forum/posts` SHALL NOT include that post in its response

#### Scenario: Soft-deleted post returns 404 on public detail

- **WHEN** a non-author, non-moderator client requests `GET /api/forum/posts/{postId}` for a soft-deleted post
- **THEN** the response SHALL be 404

#### Scenario: Moderator sees deleted post with state indicator

- **WHEN** a moderator or administrator accesses the moderation post list or audit endpoint
- **THEN** soft-deleted posts SHALL appear with `state: "deleted"` and SHALL include their full content, `DeletedAtUtc`, and `DeletedBySub`

#### Scenario: Tags UseCount decremented on soft delete

- **WHEN** a post with tags is soft-deleted
- **THEN** each tag present in `forum_tags` SHALL have its `UseCount` decremented by 1 (same as permanent delete behavior)
