## MODIFIED Requirements

### Requirement: Featured posts ordered by FeaturedAtUtc descending
When the featured filter is active (without keyword search `q`), the system SHALL order results by `FeaturedAtUtc` descending. Posts with null `FeaturedAtUtc` SHALL fall back to `CreatedAtUtc` descending. Ties SHALL be resolved by creation time descending then ID ascending. The `sort` parameter (`latest`/`hot`/`trending`) SHALL be ignored when `featured=true` is active and `q` is absent.

#### Scenario: Featured feed is ordered by featured time
- **WHEN** a client requests `GET /api/forum/posts` with `featured=true`, valid pagination, and without `q`
- **THEN** returned items SHALL be ordered by `FeaturedAtUtc` descending
- **AND** items with null `FeaturedAtUtc` SHALL appear after items with non-null `FeaturedAtUtc`, ordered by `CreatedAtUtc` descending within that null group

#### Scenario: Featured feed ordering is independent of sort parameter
- **WHEN** a client requests `GET /api/forum/posts` with `featured=true`, `sort=hot` or `sort=trending`, and without `q`
- **THEN** returned items SHALL follow the featured ordering rule (FeaturedAtUtc descending) and SHALL NOT apply hot or trending ordering
