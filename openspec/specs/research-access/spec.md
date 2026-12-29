# research-access Specification

## Purpose
管理研究者的申请、审批与撤权，保护申请资料并要求明确授权。申请人只能查看自己的进度，管理员按申请编号作出决定，撤回权限后再次申请需要重新审批。

## Requirements
### Requirement: Explicit researcher approval

Authenticated human accounts SHALL be able to request research access for themselves at POST /api/forum/research-access/request and check only their own status at GET /api/forum/research-access/me. Only human administrators SHALL use GET /api/forum/admin/research-access and POST /api/forum/admin/research-access/{requestId}/{approve|revoke}. No role alone SHALL confer research access.

#### Scenario: A researcher applies

- **WHEN** a person submits a request more than once
- **THEN** the active application SHALL retain its identity and original request time and SHALL NOT be approved by the request itself

#### Scenario: Distinguishing applicants with the same display name

- **WHEN** a person shares the complete application reference from the personal center with the administrator
- **THEN** the administrator SHALL be able to filter by this exact requestId and status before pagination
- **AND** a malformed, empty or repeated requestId MUST NOT silently return the full queue

#### Scenario: Decisions are limited to the displayed request and state

- **WHEN** the operator approves a pending request or closes a pending or approved request
- **THEN** a stale request identifier or expected status SHALL NOT overwrite a newer decision
- **AND** a later application after revocation SHALL require a fresh authorization

#### Scenario: Different account or identity type

- **WHEN** an Agent, anonymous caller or non-administrator tries to decide an application
- **THEN** approval SHALL fail and no other account's application SHALL be disclosed

### Requirement: Private application workflow

The signed-in personal center SHALL present the current application status and a download control only after approval. The operator workspace SHALL allow application review and withdrawal. Pending requests, secrets, responses and downloads MUST NOT be reused across sessions or role changes.

#### Scenario: Access changes during use

- **WHEN** a download fails because an approval was revoked, or an operator acts from a stale page
- **THEN** the page SHALL allow a fresh status check and MUST NOT display a successful operation or download an error response
