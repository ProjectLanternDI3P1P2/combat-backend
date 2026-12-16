# Orchestrate the end-of-combat loot as a saga

The end of a won combat changes state owned by two services: Rewards credits the
loot, Dungeon applies the result to the run. ADR-GLOB-005 forbids distributed
database transactions and two-phase commit, and allows a Saga when a workflow
modifies several services, needs an overall outcome and requires compensation
after partial failure. This workflow meets those conditions: the loot must not be
kept when Dungeon refuses the result for good.

Combat orchestrates the workflow as a saga, with reservation and confirmation
rather than a destructive grant followed by compensation:

1. Combat reserves the loot of every defeated enemy in Rewards
   (`ReserveEnemyLoot`). A boss encounter reserves the boss loot only, once per
   combat. The items are held as reserved and cannot be used.
2. Combat reports the result to Dungeon (`ReportCombatResult`).
3. If Dungeon accepted the result, Combat confirms the loot (`ConfirmEnemyLoot`).
   If Dungeon refused it for good, Combat releases it (`ReleaseEnemyLoot`), which
   is the compensation.

The step reached is persisted on the combat (`CombatLootStatus`). Each step is a
local transaction in its owning service; Combat records the answer in its own
command (ADR-0034), never inside a network call. Every call is idempotent: the
enemy id (the combat fighter id, or the combat id for a boss) is the idempotency
cause in Rewards, the combat id is the command id in Dungeon (ADR-0025). The
existing pending-report worker resumes any combat from its last recorded step.

A lost combat has no loot and only reports its result. A hero whose inventory is
full receives nothing and the combat still ends. If Rewards refuses the
reservation for good, the enemies already reserved are released and the combat
ends without loot.

## Considered Options

Two-phase commit between the Combat, Rewards and Dungeon databases: rejected by
ADR-GLOB-005 (coupling, a service outage blocks every combat end).

Grant the loot, report the result, and accept that the loot is kept when Dungeon
refuses: simpler, but grants loot for a result the run never applied.

Grant the loot, then revoke it on refusal: the items could already be used,
equipped or sold, so the compensation could fail.

## Consequences

Loot shows as reserved for a short time after a victory, and stays reserved while
Dungeon cannot be reached.

Combat and Rewards share the steps of the saga through `reward_enemy_loot_v1`.

A definitive refusal from Rewards during confirmation or release means the two
services disagree; the combat is closed and the inconsistency is logged for an
operator.
