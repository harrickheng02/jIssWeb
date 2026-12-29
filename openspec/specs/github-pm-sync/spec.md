# github-pm-sync Specification

## Purpose

Define how the planning CLI selects GitHub or Gitee, previews local changes and synchronizes milestones, issues and labels with the selected repository.

## Requirements
### Requirement: Gitee sync uses API v5 with private token

When targeting Gitee, remote operations SHALL use Gitee API v5 with a private token from `GITEE_ACCESS_TOKEN`. Credentials SHALL NOT be committed.

#### Scenario: Missing token

- **WHEN** a Gitee remote operation runs without a configured token
- **THEN** it SHALL exit with a clear error before sending requests

### Requirement: Milestone idempotent alignment

Both providers SHALL match milestones by exact title across open and closed milestones and create missing titles before associating issues. Gitee SHALL leave existing milestones unchanged.

#### Scenario: Second run

- **WHEN** the sync runs twice with the same milestone titles
- **THEN** it SHALL NOT create duplicate milestones with those titles

### Requirement: Issue creation and update with labels

Both providers SHALL match issues by supplied number with title fallback, create missing issues, update matches and associate milestones by title. GitHub SHALL exclude pull requests, use Chinese labels for specified priority levels other than 不指定 and distinguish progressing and rejected via state labels. Gitee SHALL use numeric priority and native issue states.

#### Scenario: Issue linked to milestone

- **WHEN** an input item specifies a milestone title that exists on the repository
- **THEN** the created or updated issue SHALL be associated with that milestone

### Requirement: Labels ensured before use

The tool SHALL ensure missing module and classification labels before applying them to issues. GitHub SHALL additionally ensure `pm-state-progressing` and `pm-state-rejected` when pushing issues.

#### Scenario: Module label applied

- **WHEN** an issue specifies a new module and a valid classification
- **THEN** the tool SHALL create the missing module label before assigning it

### Requirement: No board column API dependency

The tool SHALL NOT require GitHub Projects or Gitee board column APIs for milestone or issue sync.

#### Scenario: Repository without board access

- **WHEN** the target repository grants milestone, label and issue access without project board access
- **THEN** milestone and issue sync SHALL still complete successfully

### Requirement: Provider selection and push preview

The tool SHALL select GitHub or Gitee from an explicit `PM_SYNC_PROVIDER`, otherwise from the repository origin, defaulting to GitHub. GitHub calls SHALL use the GitHub REST API with a bearer token from `GITHUB_TOKEN` or `GH_TOKEN`. Remote operations including pull previews SHALL require configured credentials. Push previews SHALL work offline without credentials.

#### Scenario: Local preview

- **WHEN** a valid plan is previewed for push
- **THEN** the tool SHALL print the local milestones and issues without sending any HTTP requests

#### Scenario: GitHub credentials missing

- **WHEN** GitHub push runs without a token
- **THEN** the tool SHALL report a credentials error before sending any HTTP requests

### Requirement: Selective GitHub milestone description updates

For an existing GitHub milestone the tool SHALL update only a supplied string description that differs from the remote description. It SHALL NOT modify title, state or due date, reopen closed milestones or delete unlisted milestones. An omitted or null description SHALL preserve existing text. Explicit empty text SHALL request clearing, with remote null equivalent to empty text.

#### Scenario: Closed milestone on a later page

- **WHEN** an input title matches a closed milestone on a later page and the supplied description differs
- **THEN** only that milestone's description SHALL change, using its repository number

#### Scenario: No change requested

- **WHEN** the description is omitted, null or equal to the existing text
- **THEN** the milestone SHALL receive no update

#### Scenario: Explicit clearing

- **WHEN** a plan supplies an empty string for a previously nonempty description
- **THEN** the description SHALL be cleared and subsequent identical pushes SHALL skip it

#### Scenario: Unsafe input or failed request

- **WHEN** the plan has duplicate milestone titles or a non-null non-string description, or listing or updating fails
- **THEN** the tool SHALL report failure without falling back to creating a replacement

#### Scenario: Milestones only

- **WHEN** a GitHub push contains no issues
- **THEN** the tool SHALL leave labels and issues untouched
