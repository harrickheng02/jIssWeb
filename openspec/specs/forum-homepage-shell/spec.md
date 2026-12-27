## Purpose

Forum-style homepage shell: content discovery, posting entry, community structure; identity in header when authenticated.
## Requirements
### Requirement: Forum homepage uses a content-first shell

The system SHALL present `/` as a forum-style homepage shell that prioritizes content discovery, posting entry, and community structure over authentication forms.

#### Scenario: User opens homepage

- **WHEN** a user visits the root route
- **THEN** the page SHALL render a forum homepage shell instead of the login or registration form

### Requirement: Homepage header exposes core community navigation

The system SHALL provide a top header with brand entry, primary navigation items, search input, a primary post entry action, and a user area that changes with authentication state.

#### Scenario: Unauthenticated header state

- **WHEN** the homepage renders for a user without a token
- **THEN** the header SHALL provide a clear entry to authentication (e.g. avatar or control that navigates to the unified login/registration route), optional global theme control, and SHALL NOT show the authenticated user menu

#### Scenario: Authenticated header state

- **WHEN** the homepage renders for a user with a token
- **THEN** the header SHALL show a user avatar or equivalent authenticated identity area and a visible post entry action

#### Scenario: Authenticated user community context in header

- **WHEN** the user opens the authenticated avatar menu (e.g. hover or focus)
- **THEN** the product MAY present community-side summary information there (e.g. level, points, check-in, unread counts) when such features exist; the homepage right column SHALL NOT duplicate that identity block solely for the same purpose

### Requirement: Homepage provides community classification and post feed

The system SHALL provide a left classification area and a central post feed area containing at least category shortcuts, feed filters, and post summary cards.

#### Scenario: User scans homepage content

- **WHEN** the homepage finishes rendering
- **THEN** the user SHALL be able to see category shortcuts and a list of post summary cards without additional navigation

### Requirement: Post summary cards expose forum metadata

The system SHALL render post summary cards with clickable title, short excerpt, author and time, tag list, and summary counters for likes, comments, and views, and SHALL visually indicate when a post is sticky.

#### Scenario: User reads a post card

- **WHEN** a post card is shown in the feed
- **THEN** the card SHALL include title, excerpt, author/time metadata, tags, like count, comment count, and view count
- **AND** when the post list item indicates the post is sticky, the card SHALL render a visible sticky marker (e.g. a label such as "置顶")

### Requirement: Homepage provides right-side community context

The system SHALL provide a right-side information area containing at least hot content list, hot tags, and announcement content. Identity and per-user community stats are not required in this column when the header avatar menu provides them.

#### Scenario: User checks community context

- **WHEN** the homepage renders on a desktop-width viewport
- **THEN** the right-side area SHALL expose hot content, hot tags, and announcement modules

### Requirement: Homepage supports responsive forum layout

The system SHALL adapt the homepage layout across desktop, tablet, and mobile widths while preserving access to the main content feed.

#### Scenario: Mobile homepage remains usable

- **WHEN** a user opens the homepage on a narrow mobile viewport
- **THEN** the layout SHALL collapse to a single-column content-first arrangement and SHALL hide or reorder side areas as needed

### Requirement: Header search drives forum post search

The forum homepage SHALL connect the header search input to the forum post search capability (`forum-post-search`): user-visible text changes SHALL trigger search requests only after debouncing, except that activating a primary submit action (e.g. pressing Enter in the search field) SHALL trigger a search immediately when the trimmed query is non-empty.

#### Scenario: Debounced input reduces requests

- **WHEN** the user types in the header search field with pauses shorter than the debounce interval
- **THEN** the client SHALL not send a search request on every keystroke

#### Scenario: Enter submits without waiting for debounce

- **WHEN** the user presses Enter with a non-empty trimmed search query
- **THEN** the client SHALL issue a search request without waiting for the debounce delay for that submission

#### Scenario: Empty query does not search

- **WHEN** the trimmed search query is empty
- **THEN** the client SHALL NOT send a keyword search request solely due to debounced input

#### Scenario: Search outcomes are visible

- **WHEN** a search request completes, fails, returns no results, or is rate limited
- **THEN** the homepage SHALL present a distinguishable loading, empty, error, or rate-limited state for the search-driven content area

### Requirement: Authenticated header exposes notification entry

The forum homepage shell SHALL expose a visible notification entry control in the top header when the user is authenticated, linking to the in-app notification list view or route.

#### Scenario: Logged-in user sees notification entry

- **WHEN** the homepage shell renders for a user with a valid session token
- **THEN** the header SHALL include a control to open notifications (e.g. icon or label)

#### Scenario: Guest does not see notification entry

- **WHEN** the homepage shell renders without an authenticated session
- **THEN** the header SHALL NOT present the authenticated-only notification entry described above

### Requirement: Notification list view states

The application SHALL provide a notification list experience that can present loading, empty, and error outcomes for the notification list request, consistent with `in-app-notifications` empty and failure handling.

#### Scenario: Empty notifications

- **WHEN** the notification list API returns success with no items for the user
- **THEN** the UI SHALL show an empty state distinct from loading and error states

#### Scenario: Notification list failure

- **WHEN** the notification list request fails (non-success HTTP or client error)
- **THEN** the UI SHALL show a failure state that is distinct from the empty list state

### Requirement: Homepage hot tags use persisted tag vocabulary

The forum homepage shell SHALL obtain right-column hot tag labels only from the read-only popular-tags HTTP contract defined in `forum-content-api`, scoped consistently with the active left classification board filter (all boards versus a specific configured board id).

#### Scenario: Hot tags align with board scope

- **WHEN** the user views the homepage or changes the selected entry in the left classification area
- **THEN** the client SHALL request popular tags using the same board scope as the central feed list uses for `boardId`
- **AND** each rendered hot tag label SHALL equal a tag string returned by that response

#### Scenario: Hot tags empty data

- **WHEN** the popular-tags response succeeds with an empty list
- **THEN** the hot-tags module SHALL show an empty state distinct from loading and distinct from request failure

#### Scenario: Hot tags request failure

- **WHEN** the popular-tags request fails
- **THEN** the hot-tags module SHALL show a failure state that is distinguishable from loading and from an empty successful list

### Requirement: Homepage hot tag selection drives central feed tag filter

The forum homepage shell SHALL update the central post feed when the user selects a hot tag so that list requests include the optional `tag` query parameter on `GET /api/forum/posts` as specified in `forum-content-api`, combined with any active `boardId` and optional keyword `q` filters using the same AND semantics as the server list endpoint.

#### Scenario: Selecting a hot tag filters the feed

- **WHEN** the user selects a rendered hot tag
- **THEN** the client SHALL issue feed requests that include the corresponding `tag` query value
- **AND** the feed SHALL only display posts returned by the server for that combined filter set

#### Scenario: Clearing active tag filter

- **WHEN** the user clears the active tag filter using the provided homepage control
- **THEN** the client SHALL omit the `tag` query parameter from subsequent feed requests
- **AND** existing board and keyword search behavior SHALL remain unchanged

#### Scenario: Post card tag uses the same feed tag filter as hot tags

- **WHEN** the user selects a tag rendered on a post summary card in the central feed
- **THEN** the client SHALL apply the same `tag` query parameter update and list refresh behavior as when selecting a hot tag in the right column

### Requirement: Homepage announcements module uses forum announcements API

The forum homepage shell SHALL load right-column announcement content only from the read-only announcements HTTP contract defined in `forum-content-api` (`GET /api/forum/announcements`), including loading, empty, and failure states consistent with other right-column modules.

#### Scenario: Announcements success and empty states

- **WHEN** the announcements request succeeds with one or more items
- **THEN** the announcement module SHALL render each item using fields returned by that API
- **WHEN** the announcements request succeeds with an empty list
- **THEN** the announcement module SHALL show an empty state distinct from loading and distinct from request failure

#### Scenario: Announcements request failure

- **WHEN** the announcements request fails
- **THEN** the announcement module SHALL show a failure state distinguishable from loading and from an empty successful list

### Requirement: Homepage hot content module uses hot post list contract

The forum homepage shell SHALL load right-column hot post summaries from `GET /api/forum/posts` using `sort=hot` and the same board scope as the central feed list uses for `boardId`. The client SHALL request the sidebar hot list with `page=1` and `pageSize=8` (not exceeding the server list maximum of 50). Each rendered hot item SHALL use the same post summary field contract as feed cards where applicable.

#### Scenario: Hot content aligns with board scope

- **WHEN** the user views the homepage or changes the selected entry in the left classification area
- **THEN** the client SHALL request hot posts using the same `boardId` query parameter semantics as the central feed list
- **AND** the client SHALL include `sort=hot` on that request
- **AND** the client SHALL use `page=1` and `pageSize=8` for that sidebar request

#### Scenario: Hot content empty data

- **WHEN** the hot posts request succeeds with an empty list of items
- **THEN** the hot content module SHALL show an empty state distinct from loading and distinct from request failure

#### Scenario: Hot content request failure

- **WHEN** the hot posts request fails
- **THEN** the hot content module SHALL show a failure state distinguishable from loading and from an empty successful list

### Requirement: Trend selection in the home feed

首页 SHALL 提供独立的趋势筛选。趋势与热门、精华列表 SHALL 保持服务端顺序。关键词搜索仍以搜索顺序为准。右侧热门列表 SHALL 继续使用相同板块的 hot 排序。

#### Scenario: Switch to trending from a later page

- **WHEN** 用户在普通帖子列表第 2 页切换到趋势
- **THEN** 客户端请求第 1 页，传递 sort=trending 并保留板块和标签，按响应顺序展示卡片

#### Scenario: Older requests complete last

- **WHEN** 较早的请求在最新筛选后返回或失败
- **THEN** 旧请求不得覆盖当前列表、计数、错误或加载状态，首屏板块和公告仍可用

#### Scenario: Board changes or signed-in users

- **WHEN** a signed-in user changes boards or pages while a previous board is loading
- **THEN** the sidebar SHALL retain only the selected board's response and the latest list SHALL keep sticky posts first and include local posts only on its first page
