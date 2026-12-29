## Purpose

本规范为 `token-identity-consistency` 能力的归档基线，汇总历次 OpenSpec 变更产出的 7 条需求及其验收场景（Scenario），作为后续变更的 MODIFIED / ADDED delta 的合并目标。
## Requirements
### Requirement: Subject-first identity claim contract
JWT payload MUST use `sub` as the primary and authoritative user identifier across services.

#### Scenario: Resource service resolves identity
- **WHEN** a resource service receives a valid bearer token
- **THEN** it MUST resolve user identity from `sub` as the primary key

### Requirement: userId semantic alias consistency
If `userId` claim is present, it MUST be exactly equal to `sub`.

#### Scenario: Token includes both claims
- **WHEN** a token contains both `sub` and `userId`
- **THEN** `userId` MUST equal `sub` with exact string equality

#### Scenario: Token includes only sub
- **WHEN** a token contains `sub` and omits `userId`
- **THEN** the token MUST still be considered structurally valid for identity extraction

### Requirement: Mismatch handling
Tokens with missing `sub`, or with `userId` present but not equal to `sub`, MUST be rejected as invalid identity tokens.

#### Scenario: Claim mismatch
- **WHEN** a token has `sub` and `userId` with different values
- **THEN** the service MUST reject the request with HTTP 401

### Requirement: User-scoped reads use server-derived sub only

Any endpoint that returns resources filtered to the authenticated caller's ownership or to a user identity SHALL derive the effective user primary key only from the validated JWT `sub`, in conformance with `openspec/specs/shared-foundation` identity parsing.

#### Scenario: Implicit current-user list has no client user id

- **WHEN** an endpoint is documented as listing resources for the current user only (for example current user's posts or replies)
- **THEN** the service SHALL NOT require the client to supply a user identifier to select the owner filter
- **AND** the filter SHALL use only `sub` from the validated token

#### Scenario: Client-supplied user id cannot override sub

- **WHEN** a request includes a path or query parameter that identifies a user for filtering user-scoped data
- **AND** the value is not equal to the caller's `sub` (exact string equality)
- **THEN** the service MUST NOT return private or user-scoped data for that identifier
- **AND** the response SHALL be HTTP 403 or 404 according to the service's uniform policy for unauthorized resource access

#### Scenario: Valid match allows query

- **WHEN** a request includes a user identifier parameter equal to `sub`
- **THEN** the service MAY apply the filter as for the current user

### Requirement: Global forum role claim

Forum-related authorization SHALL use a single string claim named `forumRole` on the access token. Allowed values are exactly `member`, `moderator`, or `admin`. User identity remains the `sub` claim; `forumRole` SHALL NOT replace `sub` as the user primary key. Per-board scope for moderators is carried in `forumBoardIds` (see below).

#### Scenario: Valid forumRole values are accepted for parsing

- **WHEN** a validated access token includes `forumRole` with value `member`, `moderator`, or `admin`
- **THEN** resource services MAY use that value for forum governance authorization decisions

#### Scenario: Omitted forumRole defaults to member

- **WHEN** a validated access token does not include `forumRole`
- **THEN** resource services SHALL treat the effective forum role as `member` for authorization purposes

#### Scenario: Invalid forumRole rejects the request

- **WHEN** a validated access token includes `forumRole` with a value other than `member`, `moderator`, or `admin`
- **THEN** the resource service SHALL reject the request with HTTP 401

### Requirement: Moderator board scope claim

When `forumRole` is `moderator`, the user-service SHALL issue a claim `forumBoardIds` with value a JSON array of board id strings (same ids as `Forum:Boards[].Id` on model-service, e.g. `["general","tech"]`). Configuration source on user-service is `Forum:Moderation:Moderators`. Model-service prefers a non-empty `forumBoardIds` list from the token; it MAY use model-service `Forum:Moderation:Moderators` when the claim is absent (legacy tokens) or when the claim is an empty array (transition / duplicate configuration).

#### Scenario: Invalid forumBoardIds rejects the request

- **WHEN** a validated access token has `forumRole` `moderator` and includes `forumBoardIds` that is not a JSON array of strings
- **THEN** the resource service SHALL reject the request with HTTP 401

#### Scenario: Admin omits board list

- **WHEN** `forumRole` is `admin`
- **THEN** `forumBoardIds` MAY be omitted

### Requirement: Account type claim

Access tokens issued by the user-service SHALL include a string claim named `accountType` with value exactly `human` or `agent`. `accountType` SHALL NOT replace `sub` as the user primary key. Resource services SHALL treat a missing `accountType` claim as `human` for authorization and quota decisions (legacy tokens).

Validation of present-but-invalid `accountType` values SHALL occur in the shared JWT `OnTokenValidated` pipeline (same layer as `forumRole` validation), so all APIs that use the common hosting extension enforce the contract.

#### Scenario: Valid accountType values are accepted for parsing

- **WHEN** a validated access token includes `accountType` with value `human` or `agent`
- **THEN** resource services MAY use that value for agent vs human policy (rate limit namespaces, CAPTCHA exemption, blocked-word bypass)

#### Scenario: Omitted accountType defaults to human

- **WHEN** a validated access token does not include `accountType`
- **THEN** resource services SHALL treat the caller as a human account for those policies
- **AND** token validation SHALL NOT fail solely due to the missing claim

#### Scenario: Invalid accountType rejects the request

- **WHEN** a validated access token includes `accountType` with a value other than `human` or `agent`
- **THEN** the shared `OnTokenValidated` handler SHALL fail the token
- **AND** the resource service SHALL reject the request with HTTP 401

### Requirement: Moderator board scope has one authoritative source

The user service SHALL issue a board scope for each moderator, including an empty JSON list for a moderator without an assigned list. A non-empty valid moderator claim SHALL be the sole source of board IDs for moderation. Authorization MUST NOT extend it with the resource server roster.

#### Scenario: Validate the role before resolving moderator access

- **WHEN** a validated token contains a forum role
- **THEN** the role SHALL be exactly one string equal to `member`, `moderator` or `admin`
- **AND** a role array, null, blank or noncanonical value SHALL be rejected with HTTP 401 on protected endpoints, while an absent role retains the legacy member default

#### Scenario: Different scopes in the token and local roster

- **WHEN** an authenticated moderator has a non-empty token scope that differs from the server roster
- **THEN** board-scoped moderation writes, audit queries and exports SHALL use only the token scope
- **AND** an out-of-scope board filter or moderator-only write SHALL be forbidden

#### Scenario: Fallback for an omitted or empty list

- **WHEN** the authenticated moderator has a legacy token with no scope field or an actual empty list
- **THEN** Model SHALL use a configured moderator roster assignment if available
- **AND** the existing unscoped global moderator behavior SHALL remain available when no assignment exists

#### Scenario: Validate the whole scope

- **WHEN** a moderator presents a board scope in the current JSON string encoding or as a native JSON array
- **THEN** the shared authentication layer SHALL normalize valid arrays into a single JSON list for downstream readers
- **AND** a malformed list, wrong type or any null, non-string or blank element SHALL result in HTTP 401 on protected endpoints without roster fallback
