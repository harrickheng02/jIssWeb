## ADDED Requirements

### Requirement: Detective season history

The authenticated personal center and points page SHALL link to the season view. A player SHALL be able to switch between monthly and quarterly standings, jump directly to a month, revisit past periods, inspect each elapsed month in a quarter and return to the current period. The view SHALL explain UTC boundaries, scoring, anonymous ties and the distinction between spendable balance and season score.

#### Scenario: Revisit a closed month

- **WHEN** the user opens a month from a historical quarter and reloads the page
- **THEN** the same month SHALL be shown, with a route back to its quarter and the current season

#### Scenario: Month boundary

- **WHEN** the user keeps the live monthly view open across a UTC rollover
- **THEN** the view SHALL reload the new month without advancing an explicitly selected historical period

#### Scenario: Quarter boundary

- **WHEN** the latest quarter changes and the player has no new scoring transactions
- **THEN** the latest view SHALL show zero points with no rank, while a link to the previous quarter SHALL retain its original results

#### Scenario: Delayed response

- **WHEN** a user changes period or signs out before a request completes
- **THEN** the previous response MUST NOT overwrite the new selection or reveal the previous account's results

#### Scenario: No activity or temporary outage

- **WHEN** a request fails, nobody has participated or the caller has not participated
- **THEN** the view SHALL distinguish the three states and offer retry for failure
