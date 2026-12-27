## Purpose

定义作者创建、修改、查看、删除和发布论坛草稿的完整流程，明确草稿列表在个人中心的展示方式，以及草稿转为公开帖子时的校验与状态变化。

## MODIFIED Requirements

### Requirement: Create draft

The system SHALL expose `POST /api/forum/posts/drafts` for authenticated clients to create a draft post. A draft SHALL be stored in `forum_posts` with `State: "draft"` and SHALL NOT appear in any public-facing post list or detail endpoint. The `boardId` field is optional at draft-creation time; `title` and `body` are also optional (supporting partial saves). The draft `AuthorSubId` SHALL be set to JWT `sub`.

#### Scenario: Authenticated user creates draft

- **WHEN** an authenticated client sends POST to `/api/forum/posts/drafts` with any combination of optional title, body, boardId, and tags
- **THEN** the response SHALL be 200 with the new draft's `id` and `State: "draft"`

#### Scenario: Draft not visible in public post list

- **WHEN** any client (authenticated or anonymous) requests `GET /api/forum/posts`
- **THEN** posts with `State: "draft"` SHALL NOT appear in the response

#### Scenario: Draft not visible via public post detail

- **WHEN** a client that is NOT the draft author requests `GET /api/forum/posts/{draftId}`
- **THEN** the response SHALL be 404

#### Scenario: Draft author can read own draft via detail endpoint

- **WHEN** an authenticated client whose `sub` matches the draft's `AuthorSubId` requests `GET /api/forum/posts/{draftId}`
- **THEN** the response SHALL be 200 with the draft content and `State: "draft"`

#### Scenario: Unauthenticated draft create rejected

- **WHEN** a client without a valid Bearer token calls POST to `/api/forum/posts/drafts`
- **THEN** the response SHALL be 401
