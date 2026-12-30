# Combat totals for an expedition

`GET /api/v1/combats/runs/{runId}/summary` returns persisted combat totals for the
end-of-run report. A trusted `X-User-Id` header is resolved through Player. The
caller must own a hero in the run's combat history or be one of its knocked-out
spectators. Missing identity returns 401; an unknown run or outsider receives 404.
Player unavailability keeps the existing 503 behavior.

The response contains `runId`, `isComplete`, `lastCombatEndedAt`, `totals` and
`heroes`. Totals include fights, victories/defeats, rounds, effective damage dealt
and taken, healing, mana restored, defeated monsters by supported class, critical
hits, attacks, abilities and items used. Only hero-to-monster damage and
hero-to-hero healing contribute to those team totals. Spell mana costs, attempted
damage, overhealing and monster healing are not counted as hero gains.

Each hero entry contains its ID, last recorded name/class/level, damage and
healing contributions, and the IDs of its victorious combats. The frontend uses
those IDs to follow asynchronous XP credits in Leaderboard. Current level and XP
come from Leaderboard; Combat does not estimate rewards or XP.

This read does not apply timers, join combat groups or change the game. It reads
only the requested indexed run, without EF tracking. An unfinished fight leaves
`isComplete` false, so an abandonment can show the recorded totals as partial.
No schema or gRPC contract change is needed. The gateway must forward the
authenticated `/api/v1/combats/runs/` prefix to Combat.
