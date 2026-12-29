# arena-recap-announcement Specification

## Purpose
在完成周结算与公开投递后自动发布周报入口，保证重复处理和历史补发不影响最新一期。公告仅保留最新可读一期的入口，不含玩家身份、成绩和自白正文。

## Requirements
### Requirement: Automatic weekly recap announcement

The forum announcement feed SHALL include at most one automatic entry for the latest available public recap. Its link SHALL open that report by week. It MUST NOT identify any player or author or include any confession content or score.

#### Scenario: A report becomes available

- **WHEN** a completed week has reached publication time and finished releasing its contents
- **THEN** a non-pinned link to that week SHALL participate in the existing announcement ordering and limit
- **AND** reading, retrying or recovering older weeks SHALL NOT create duplicate entries or displace a newer recap with an older one

#### Scenario: No public report

- **WHEN** there is no eligible week or the optional recap lookup is temporarily unavailable
- **THEN** existing announcements SHALL remain readable with their original order and cache behavior
