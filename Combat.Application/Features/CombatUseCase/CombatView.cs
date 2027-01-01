using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;

namespace Combat.Application.Features.CombatUseCase;

/// <summary>Authoritative state of a combat sent to clients (CombatHub snapshot, REST read).</summary>
public sealed record CombatView(
    Guid CombatId,
    Guid RunId,
    Guid EncounterId,
    int Floor,
    EncounterType EncounterType,
    CombatStatus Status,
    CombatResult? Result,
    int Round,
    int Turn,
    Guid? ActiveFighterId,
    DateTimeOffset? TurnDeadline,
    int TurnDurationSeconds,
    IReadOnlyList<Guid> UpcomingTurns,
    IReadOnlyList<CombatFighterView> Fighters,
    IReadOnlyList<FightEvent> Events
)
{
    public static CombatView From(CombatInstance combat)
    {
        ArgumentNullException.ThrowIfNull(combat);
        return new CombatView(
            combat.CombatId,
            combat.RunId,
            combat.EncounterId,
            combat.Floor,
            combat.EncounterType,
            combat.Status,
            combat.Result,
            combat.Round,
            combat.Turn,
            combat.ActiveFighterId,
            combat.TurnDeadline,
            combat.CurrentTurnDurationSeconds,
            combat.UpcomingTurns(),
            [
                .. combat.Fighters.Select(fighter =>
                    CombatFighterView.From(
                        fighter,
                        combat.DodgeChanceOf(fighter),
                        combat.HeroDodgeChanceOf(fighter)
                    )
                ),
            ],
            combat.Events
        );
    }
}

public sealed record CombatFighterView(
    Guid FighterId,
    FighterType Type,
    Guid ExternalId,
    string Name,
    int Level,
    int CurrentHp,
    int MaxHp,
    int CurrentMana,
    int MaxMana,
    int Attack,
    int Defense,
    int Speed,
    FighterState State,
    bool IsDefending,
    IReadOnlyList<FighterEffect> Effects,
    IReadOnlyList<FighterAbility> Abilities,
    FighterVisual Visual,
    FighterWeapon? ActiveWeapon,
    IReadOnlyList<FighterItem> Items,
    FighterStats BaseStats,
    IReadOnlyList<StatModifier> StatModifiers,
    int CriticalChance,
    int? DodgeChance,
    int? HeroDodgeChance,
    CombatTraits? Traits = null
)
{
    public static CombatFighterView From(Fighter fighter, int? dodgeChance, int? heroDodgeChance) =>
        new(
            fighter.FighterId,
            fighter.Type,
            fighter.ExternalId,
            fighter.Name,
            fighter.Level,
            fighter.CurrentHp,
            fighter.MaxHp,
            fighter.CurrentMana,
            fighter.MaxMana,
            fighter.EffectiveStat(ItemEffectKind.BuffAttack, fighter.Stats.Attack),
            fighter.EffectiveStat(ItemEffectKind.BuffDefense, fighter.Stats.Defense),
            fighter.Stats.Speed,
            fighter.State,
            fighter.IsDefending,
            fighter.Effects,
            fighter.Abilities,
            fighter.Visual,
            fighter.InitialState.ActiveWeapon,
            [
                .. fighter.Items.Where(item =>
                    item.Effects.Count > 0 && item.Effects.All(effect => effect.IsSupported)
                ),
            ],
            fighter.InitialState.BaseStats,
            fighter.InitialState.StatModifiers,
            fighter.CriticalChance,
            dodgeChance,
            heroDodgeChance,
            fighter.Traits
        );
}
