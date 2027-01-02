using Combat.Domain.Entities;
using Combat.Domain.Enums;

namespace Combat.Domain.ValueObjects;

/// <summary>
/// Server observations, persisted atomically with the combat. Client animation
/// events cannot recover over-healing, the source of a tick or a guard lost on KO.
/// The 1-based position in each list is its immutable sequence.
/// </summary>
public sealed class CombatHistory
{
    public uint? RulesetVersion { get; init; }
    public string? RoomKey { get; init; }
    public DateTimeOffset TurnStartedAt { get; set; }
    public bool Incomplete { get; set; }
    public List<ResolvedAction> Actions { get; init; } = [];
    public List<ResolvedEffect> Effects { get; init; } = [];

    internal void Act(
        FightAction action,
        Fighter actor,
        int turn,
        DateTimeOffset at,
        bool automatic = false
    )
    {
        FighterAbility? ability =
            action.Type == FightActionType.Ability
                ? actor.Abilities.First(a => a.Code == action.AbilityCode)
                : null;
        Actions.Add(
            new ResolvedAction(
                action.CommandId,
                actor.FighterId,
                action.Type,
                turn,
                TurnStartedAt,
                at,
                automatic
            )
            {
                ReceivedAt = automatic ? null : action.ReceivedAt ?? at,
                DebitAppliedAt = action.DebitAppliedAt,
                ConfirmedAt = action.ConfirmedAt,
                Skill = ability,
                ManaBefore = actor.CurrentMana,
                Item =
                    action.Type == FightActionType.Item
                        ? actor.FindItem(action.ItemId!.Value)
                        : null,
            }
        );
    }

    /// <summary>A delayed tick points to its original application, even across a reload.</summary>
    internal int Observe(
        Fighter target,
        EffectState before,
        EffectOutcome outcome,
        int turn,
        int? source = null
    )
    {
        if (Actions.Count == 0 || source is <= 0 || source > Effects.Count)
        {
            Incomplete = true;
            return 0;
        }
        var index = source.HasValue ? Effects[source.Value - 1].ActionSeq : Actions.Count;
        var at = source.HasValue ? TurnStartedAt : Actions[index - 1].EndedAt;
        Effects.Add(
            new ResolvedEffect(
                index,
                turn,
                target.FighterId,
                before,
                EffectState.Of(target),
                outcome,
                at
            )
            {
                SourceEffectSeq = source,
            }
        );
        return Effects.Count;
    }
}

public sealed record ResolvedAction(
    Guid CommandId,
    Guid ActorId,
    FightActionType Kind,
    int Turn,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    bool Automatic
)
{
    public DateTimeOffset? ReceivedAt { get; init; }
    public DateTimeOffset? DebitAppliedAt { get; init; }
    public DateTimeOffset? ConfirmedAt { get; init; }
    public FighterAbility? Skill { get; init; }
    public FighterItem? Item { get; init; }
    public int ManaBefore { get; init; }
}

public sealed record ResolvedEffect(
    int ActionSeq,
    int Turn,
    Guid TargetId,
    EffectState Before,
    EffectState After,
    EffectOutcome Outcome,
    DateTimeOffset At
)
{
    public int? SourceEffectSeq { get; init; }
}

public readonly record struct EffectState(int Hp, int Mana, bool Defending)
{
    public static EffectState Of(Fighter fighter) =>
        new(fighter.CurrentHp, fighter.CurrentMana, fighter.IsDefending);
}

public sealed record EffectOutcome(string Kind, string Code, int Amount = 0)
{
    public Guid? PowerOwnerId { get; init; }
    public int? RawAmount { get; init; }
    public int? AfterDefense { get; init; }
    public int? BeforeGuard { get; init; }
    public int? HealPotential { get; init; }
    public bool Critical { get; init; }
    public bool Dodged { get; init; }
}
