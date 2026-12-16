using Combat.Application.Ports;
using Combat.Domain.Entities;
using Combat.Domain.Enums;

namespace Combat.Application.Services;

/// <summary>
/// Which loot a won combat hands out. A boss encounter earns the boss loot only, once per
/// combat; any other encounter earns the loot of every defeated monster. The enemy ids are
/// stable, so every retry of the saga reserves, confirms or releases the same loot.
/// </summary>
public static class CombatLootPlan
{
    public static IReadOnlyList<LootReservationRequest> For(CombatInstance combat)
    {
        ArgumentNullException.ThrowIfNull(combat);

        // Fallen heroes still share the loot; Rewards applies its own eligibility rules.
        List<LootParticipant> participants =
        [
            .. combat
                .Fighters.Where(fighter => fighter.Type == FighterType.Hero)
                .Select(fighter => new LootParticipant(fighter.ExternalId, fighter.IsKnockedOut)),
        ];

        if (combat.EncounterType == EncounterType.Boss)
        {
            return [new(combat.RunId, combat.CombatId, LootEnemyKind.Boss, participants)];
        }

        return
        [
            .. combat
                .Fighters.Where(fighter =>
                    fighter.Type == FighterType.Monster && fighter.IsKnockedOut
                )
                .Select(fighter => new LootReservationRequest(
                    combat.RunId,
                    fighter.FighterId,
                    LootEnemyKind.Monster,
                    participants
                )),
        ];
    }

    public static IReadOnlyList<Guid> EnemyIds(CombatInstance combat) =>
        [.. For(combat).Select(request => request.EnemyId)];
}
