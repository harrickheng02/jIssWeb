## Purpose

规定帖子列表通过 q 参数进行关键词搜索时的匹配范围、板块过滤、排序与分页方式，保证搜索结果沿用帖子摘要结构，并明确无效参数和请求限流的处理规则。

## MODIFIED Requirements

### Requirement: Forum post search query parameter

The system SHALL support an optional case-insensitive keyword search on `GET /api/forum/posts` via a single query parameter named `q` that filters posts where the trimmed keyword matches the post title as a substring OR matches `AuthorSubId` as a substring.

#### Scenario: Search returns summaries consistent with feed list

- **WHEN** a client requests `GET /api/forum/posts` with valid `page`, `pageSize`, and a non-empty `q` after trimming
- **THEN** the response SHALL be a paginated list using the same post summary field contract as the non-search list endpoint
- **AND** each item SHALL refer only to posts that satisfy the keyword filter combined with any valid `boardId` filter when provided

#### Scenario: Search combined with valid board filter

- **WHEN** a client sends both `q` and a valid `boardId`
- **THEN** results SHALL be limited to posts in that board and matching `q`

#### Scenario: Empty search query rejected

- **WHEN** a client sends `q` present in the query string but empty or whitespace-only after trimming
- **THEN** the response SHALL be 400 with the unified error contract (e.g. code `INVALID_SEARCH_QUERY`)

#### Scenario: No q preserves existing list behavior

- **WHEN** a client omits `q` entirely
- **THEN** the endpoint SHALL behave as the existing forum posts list without keyword filtering
