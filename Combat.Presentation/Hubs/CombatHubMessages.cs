using Combat.Application.Features.CombatUseCase;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;

namespace Combat.Presentation.Hubs;

public sealed record JoinCombatRequest(Guid CombatId);

/// <param name="Type">"attack", "ability", "defend" or "pass". There is no way to flee.</param>
/// <param name="AbilityCode">Code of the ability, for "ability".</param>
public sealed record SubmitActionRequest(
    Guid CommandId,
    Guid CombatId,
    Guid ActorId,
    string Type,
    Guid? TargetId,
    string? AbilityCode,
    Guid? ItemId = null
);

public sealed record PassTurnRequest(Guid CommandId, Guid CombatId, Guid ActorId);

public static class CombatCommandErrorCodes
{
    public const string Validation = "validation";
    public const string Forbidden = "forbidden";
    public const string NotFound = "notFound";
    public const string Refused = "refused";
    public const string Conflict = "conflict";
    public const string Internal = "internal";
}

public sealed record CombatCommandError(string Code, string Message);

/// <summary>Explicit acknowledgement of every Hub call.</summary>
/// <param name="Events">Events produced by this command only, for the client to animate.</param>
public sealed record CombatCommandResult(
    Guid? CommandId,
    bool Accepted,
    CombatCommandError? Error,
    CombatSnapshotDto? Snapshot,
    IReadOnlyList<CombatEventDto> Events
)
{
    public static CombatCommandResult Accept(
        Guid? commandId,
        CombatSnapshotDto snapshot,
        IReadOnlyList<CombatEventDto>? events = null
    ) => new(commandId, true, null, snapshot, events ?? []);

    public static CombatCommandResult Refuse(Guid? commandId, string code, string message) =>
        new(commandId, false, new CombatCommandError(code, message), null, []);
}

/// <summary>Combat snapshot sent to clients; field names are the wire contract.</summary>
/// <param name="Round">The round being played, or the last one once the combat is over.</param>
public sealed record CombatSnapshotDto(
    Guid Id,
    Guid RunId,
    Guid EncounterId,
    string Trigger,
    string Status,
    string? Result,
    int Floor,
    int Round,
    CombatTurnDto? Turn,
    IReadOnlyList<Guid> UpcomingTurns,
    IReadOnlyList<CombatFighterDto> Fighters,
    IReadOnlyList<CombatEventDto> Log
)
{
    public static CombatSnapshotDto From(CombatView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new CombatSnapshotDto(
            view.CombatId,
            view.RunId,
            view.EncounterId,
            view.EncounterType == EncounterType.Boss ? "boss" : "collision",
            view.Status == CombatStatus.Completed ? "finished" : "active",
            view.Result switch
            {
                CombatResult.Victory => "victory",
                CombatResult.Defeat => "defeat",
                CombatResult.Fled => "fled",
                _ => null,
            },
            view.Floor,
            view.Round,
            view.ActiveFighterId is { } actorId
                ? new CombatTurnDto(
                    view.Turn,
                    view.Round,
                    actorId,
                    view.TurnDeadline,
                    view.TurnDurationSeconds
                )
                : null,
            view.UpcomingTurns,
            [.. view.Fighters.Select(CombatFighterDto.From)],
            [.. view.Events.Select(CombatEventDto.From)]
        );
    }
}

/// <param name="DeadlineUtc">Server deadline of the hero's turn: the server clock decides.</param>
public sealed record CombatTurnDto(
    int Number,
    int Round,
    Guid ActorId,
    DateTimeOffset? DeadlineUtc,
    int TimeMaxSeconds
);

/// <param name="Attack">
/// Effective value, like Defense and Speed: the one the engine uses, equipment and potions included.
/// </param>
/// <param name="BaseStats">Stats of the hero in Player, before any bonus.</param>
/// <param name="Bonuses">What the equipment adds to the base stats for the whole combat.</param>
/// <param name="CriticalChance">Chance, in percent, that a blow of the fighter is critical.</param>
/// <param name="DodgeChance">
/// Chance, in percent, that the active hero's blow misses this monster. Null for a hero, for a
/// knocked-out fighter and when no hero is active.
/// </param>
/// <param name="HeroDodgeChance">
/// Chance, in percent, that this monster's blow misses the active hero, given without guard: the
/// guard of the hero ends when its turn starts. Null for a hero, for a knocked-out fighter and when
/// no hero is active.
/// </param>
public sealed record CombatFighterDto(
    Guid Id,
    string Side,
    string Type,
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
    string State,
    bool IsDefending,
    IReadOnlyList<CombatEffectDto> Effects,
    IReadOnlyList<CombatAbilityDto> Abilities,
    CombatVisualDto Visual,
    FighterWeapon? ActiveWeapon,
    IReadOnlyList<FighterItem> Items,
    CombatStatsDto BaseStats,
    IReadOnlyList<CombatBonusDto> Bonuses,
    int CriticalChance,
    int? DodgeChance,
    int? HeroDodgeChance,
    CombatTraits? Traits = null
)
{
    public static CombatFighterDto From(CombatFighterView fighter)
    {
        string side = fighter.Type == FighterType.Hero ? "hero" : "monster";
        return new CombatFighterDto(
            fighter.FighterId,
            side,
            side,
            fighter.ExternalId,
            fighter.Name,
            fighter.Level,
            fighter.CurrentHp,
            fighter.MaxHp,
            fighter.CurrentMana,
            fighter.MaxMana,
            fighter.Attack,
            fighter.Defense,
            fighter.Speed,
            fighter.State == FighterState.KnockedOut ? "outOfCombat" : "active",
            fighter.IsDefending,
            [
                .. fighter.Effects.Select(effect => new CombatEffectDto(
                    effect.EffectId,
                    effect.Name,
                    effect.Kind.ToString(),
                    effect.RemainingTurns
                )),
            ],
            [
                .. fighter.Abilities.Select(ability => new CombatAbilityDto(
                    ability.Code,
                    ability.Name,
                    ability.ManaCost,
                    ability.Target.ToString(),
                    ability.Power
                )),
            ],
            CombatVisualDto.From(fighter.Visual),
            fighter.ActiveWeapon,
            fighter.Items,
            CombatStatsDto.From(fighter.BaseStats),
            [.. fighter.StatModifiers.Select(CombatBonusDto.From)],
            fighter.CriticalChance,
            fighter.DodgeChance,
            fighter.HeroDodgeChance,
            fighter.Traits
        );
    }
}

public sealed record CombatStatsDto(int Attack, int Defense, int Speed)
{
    public static CombatStatsDto From(FighterStats stats) =>
        new(stats.Attack, stats.Defense, stats.Speed);
}

/// <param name="Source">"Weapon" or "Equipment".</param>
/// <param name="Stat">"Attack", "Defense" or "Speed".</param>
/// <param name="Type">"Flat" (stat points) or "Percent" (10 means +10 %).</param>
/// <param name="Value">Negative for a debuff.</param>
public sealed record CombatBonusDto(string Source, string Stat, string Type, double Value)
{
    public static CombatBonusDto From(StatModifier modifier) =>
        new(
            modifier.Source.ToString(),
            modifier.Stat.ToString(),
            modifier.Percent ? "Percent" : "Flat",
            modifier.Value
        );
}

/// <param name="Kind">"Buff", "Debuff" or "StatusEffect".</param>
/// <param name="RemainingTurns">Null for an effect with no intrinsic duration.</param>
public sealed record CombatEffectDto(Guid Id, string Name, string Kind, int? RemainingTurns);

public sealed record CombatAbilityDto(
    string Code,
    string Name,
    int ManaCost,
    string TargetType,
    int Power
);

/// <summary>Codes only, never an image: the client owns the catalogues.</summary>
public sealed record CombatVisualDto(
    string Kind,
    string? ClassCode,
    CombatAppearanceDto? Appearance,
    string? SpriteKey,
    bool IsBoss
)
{
    public IReadOnlyList<FighterEquipmentItem>? Equipment { get; init; }

    public static CombatVisualDto From(FighterVisual visual) =>
        new(
            visual.Kind,
            visual.ClassCode,
            visual.HasAppearance
                ? new CombatAppearanceDto(
                    visual.SkinTone!.Value,
                    visual.HairStyle!,
                    visual.HairColor,
                    visual.Gender
                )
                : null,
            visual.SpriteKey,
            visual.IsBoss
        )
        {
            Equipment = visual.Equipment,
        };
}

public sealed record CombatAppearanceDto(
    int SkinTone,
    string HairStyle,
    int? HairColor,
    string? Gender
);

/// <param name="Type">camelCase event type, e.g. "attacked", "damaged", "knockedOut".</param>
public sealed record CombatEventDto(
    int Sequence,
    int Turn,
    string Type,
    Guid? ActorId,
    Guid? TargetId,
    int Amount,
    string? Label,
    bool IsCritical
)
{
    public static CombatEventDto From(FightEvent fightEvent)
    {
        string name = fightEvent.Type.ToString();
        return new CombatEventDto(
            fightEvent.Sequence,
            fightEvent.Turn,
            char.ToLowerInvariant(name[0]) + name[1..],
            fightEvent.ActorId,
            fightEvent.TargetId,
            fightEvent.Amount,
            fightEvent.Label,
            fightEvent.IsCritical
        );
    }
}
