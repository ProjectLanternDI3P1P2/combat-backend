using System.Text.Json;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using Combat.Infrastructure.Persistence.Records;

namespace Combat.Infrastructure.Messaging;

/// <summary>
/// Reconcile C08 with the server replay log and the original item prescriptions.
/// A missing dodge or a full heal followed by damage can leave identical end states.
/// </summary>
internal static class CombatEffectAudit
{
    internal static (int ExpectedCount, bool Verified) Verify(
        CombatInstanceRecord combat,
        CombatHistory history
    )
    {
        var replay = JsonSerializer.Deserialize<List<FightEvent>>(
            combat.EventsJson,
            JsonSerializerOptions.Web
        )!;
        var visible = replay
            .Where(e =>
                e.Type
                    is FightEventType.Damaged
                        or FightEventType.Missed
                        or FightEventType.Healed
                        or FightEventType.ManaRestored
                        or FightEventType.Defended
            )
            .ToArray();
        // These applications produce no animation. Their later ticks do.
        int expected =
            visible.Length
            + history.Actions.Sum(a =>
                a.Item?.Effects.Count(e =>
                    e.Kind
                        is ItemEffectKind.BuffAttack
                            or ItemEffectKind.BuffDefense
                            or ItemEffectKind.RegenHp
                ) ?? 0
            );
        return (
            expected,
            !history.Incomplete
                && expected == history.Effects.Count
                && Replay(combat, history, visible)
        );
    }

    private static bool MatchesPower(PowerOperation op, string kind, bool self, bool ally) =>
        op switch
        {
            PowerOperation.BloodPrice => self && kind == "damage",
            PowerOperation.RestoreMana or PowerOperation.ManaRefund => self && kind == "mana",
            PowerOperation.RecoverHealth or PowerOperation.MissingHealth => self && kind == "heal",
            PowerOperation.HealParty => ally && kind == "heal",
            PowerOperation.Shockwave
            or PowerOperation.Explosion
            or PowerOperation.Ricochet
            or PowerOperation.Retaliate => !ally && kind == "damage",
            _ => false,
        };

    private static bool Replay(
        CombatInstanceRecord combat,
        CombatHistory history,
        FightEvent[] visible
    )
    {
        var fighters = combat.Fighters.ToDictionary(f => f.FighterId);
        var state = combat.Fighters.ToDictionary(
            f => f.FighterId,
            f => (Hp: f.InitialCurrentHp, Mana: f.InitialCurrentMana)
        );
        int effect = 0,
            animation = 0;
        for (int i = 0; i < history.Actions.Count; i++)
        {
            var action = history.Actions[i];
            if (action.Turn != i + 1 || !state.ContainsKey(action.ActorId))
                return false;
            while (
                effect < history.Effects.Count
                && history.Effects[effect] is { SourceEffectSeq: int source } tick
                && tick.Turn == action.Turn
            )
            {
                if (
                    source < 1
                    || source > effect
                    || tick.TargetId != action.ActorId
                    || history.Effects[source - 1] is not { Outcome.Kind: "regeneration" } origin
                    || origin.TargetId != tick.TargetId
                    || origin.ActionSeq != tick.ActionSeq
                    || origin.Turn >= tick.Turn
                    || tick.Outcome.Kind != "heal"
                    || tick.Outcome.Code != "regen_hp"
                    || !Apply(tick, action.ActorId)
                )
                    return false;
                effect++;
            }
            var actor = state[action.ActorId];
            int cost = action.Skill?.ManaCost ?? 0;
            if (actor.Hp <= 0 || action.ManaBefore != actor.Mana || cost > actor.Mana)
                return false;
            state[action.ActorId] = (actor.Hp, actor.Mana - cost);
            var directEffects = new List<ResolvedEffect>();
            var regeneration = new HashSet<string>();
            while (effect < history.Effects.Count && history.Effects[effect].Turn == action.Turn)
            {
                var direct = history.Effects[effect++];
                bool secondary =
                    direct.Outcome.Code is "life_steal" or "thorns" or "gear_hp" or "gear_mana";
                Guid sourceId = action.ActorId;
                if (direct.Outcome.PowerOwnerId is Guid owner)
                {
                    if (
                        history.RulesetVersion is not >= 3
                        || !fighters.TryGetValue(owner, out var bearer)
                        || bearer.Type != FighterType.Hero
                        || bearer.TraitsJson is null
                        || !fighters.TryGetValue(direct.TargetId, out var recipient)
                        || direct.Outcome.Kind is not ("damage" or "heal" or "mana")
                        || direct.Before.Hp <= 0
                        || state[owner].Hp <= 0
                    )
                        return false;
                    var gear = JsonSerializer
                        .Deserialize<CombatTraits>(bearer.TraitsJson, JsonSerializerOptions.Web)
                        ?.Gear;
                    var power = gear?.Powers.FirstOrDefault(p =>
                        "power_" + p.Code == direct.Outcome.Code
                    );
                    if (
                        power is null
                        || !MatchesPower(
                            power.Operation,
                            direct.Outcome.Kind,
                            owner == direct.TargetId,
                            recipient.Type == FighterType.Hero
                        )
                    )
                        return false;
                    sourceId = owner;
                }
                else if (direct.Outcome.Code.StartsWith("power_", StringComparison.Ordinal))
                    return false;
                else if (secondary)
                {
                    if (direct.TargetId != action.ActorId || history.RulesetVersion is not >= 2)
                        return false;
                    if (direct.Outcome.Code is "gear_hp" or "gear_mana")
                    {
                        if (
                            action.Kind == FightActionType.Pass
                            || !regeneration.Add(direct.Outcome.Code)
                            || direct.Outcome.Kind
                                != (direct.Outcome.Code == "gear_hp" ? "heal" : "mana")
                        )
                            return false;
                    }
                    else
                    {
                        if (
                            directEffects.LastOrDefault()
                            is not { Outcome.Kind: "damage", Outcome.Amount: > 0 } strike
                        )
                            return false;
                        if (direct.Outcome.Code == "thorns")
                            sourceId = strike.TargetId;
                        if (
                            direct.Outcome.Kind
                            != (direct.Outcome.Code == "thorns" ? "damage" : "heal")
                        )
                            return false;
                    }
                }
                else
                    directEffects.Add(direct);
                if (
                    direct.SourceEffectSeq.HasValue
                    || direct.ActionSeq != i + 1
                    || !Apply(direct, sourceId)
                )
                    return false;
            }
            if (!MatchesAction(action, directEffects))
                return false;
        }
        return effect == history.Effects.Count
            && animation == visible.Length
            && combat.Fighters.All(f => state[f.FighterId] == (f.CurrentHp, f.CurrentMana));

        bool Apply(ResolvedEffect row, Guid actorId)
        {
            if (
                !fighters.TryGetValue(row.TargetId, out var fighter)
                || state[row.TargetId] != (row.Before.Hp, row.Before.Mana)
            )
                return false;
            var result = row.Outcome;
            long hp = row.Before.Hp,
                mana = row.Before.Mana;
            if (result.Kind is not ("buff" or "regeneration"))
            {
                if (animation == visible.Length)
                    return false;
                var entry = visible[animation++];
                var kind = result.Kind switch
                {
                    "damage" => result.Dodged ? FightEventType.Missed : FightEventType.Damaged,
                    "heal" => FightEventType.Healed,
                    "mana" => FightEventType.ManaRestored,
                    "defend" => FightEventType.Defended,
                    _ => (FightEventType)(-1),
                };
                if (
                    entry.Type != kind
                    || entry.Turn != row.Turn
                    || entry.ActorId != actorId
                    || entry.TargetId != row.TargetId
                    || entry.Amount != result.Amount
                    || entry.IsCritical != result.Critical
                )
                    return false;
                if (result.Kind == "damage")
                    hp -= result.Amount;
                if (result.Kind == "heal")
                    hp += result.Amount;
                if (result.Kind == "mana")
                    mana += result.Amount;
            }
            if (
                result.Amount < 0
                || hp < 0
                || hp > fighter.MaxHp
                || hp != row.After.Hp
                || mana < 0
                || mana > fighter.MaxMana
                || mana != row.After.Mana
            )
                return false;
            state[row.TargetId] = (row.After.Hp, row.After.Mana);
            return true;
        }

        bool MatchesAction(ResolvedAction action, List<ResolvedEffect> direct)
        {
            if (action.Kind == FightActionType.Item)
            {
                return action.Item is { } item
                    && item.Effects.Count == direct.Count
                    && item.Effects.Zip(direct)
                        .All(pair =>
                            pair.Second.TargetId == action.ActorId
                            && (pair.First.Kind, pair.Second.Outcome.Code)
                                is
                                    (ItemEffectKind.RestoreHp, "restore_hp")
                                    or
                                    (ItemEffectKind.RestoreMana, "restore_mana")
                                    or
                                    (ItemEffectKind.RegenHp, "regen_hp")
                                    or
                                    (ItemEffectKind.BuffAttack, "buff_attack")
                                    or
                                    (ItemEffectKind.BuffDefense, "buff_defense")
                        );
            }
            if (action.Skill?.Target == AbilityTarget.AllEnemies)
            {
                // All initially standing targets of this action, including those just knocked out.
                var targets = direct.Select(e => e.TargetId).ToHashSet();
                return targets.Count == direct.Count
                    && direct.Count > 0
                    && direct.All(e =>
                        fighters[e.TargetId].Type == FighterType.Monster
                        && e.Outcome.Kind == "damage"
                        && e.Before.Hp > 0
                    )
                    && fighters.Values.All(f =>
                        f.Type != FighterType.Monster
                        || state[f.FighterId].Hp == 0
                        || targets.Contains(f.FighterId)
                    );
            }
            return action.Kind switch
            {
                FightActionType.Pass => direct.Count == 0,
                FightActionType.Defend => direct is [{ Outcome.Kind: "defend" }],
                FightActionType.Attack => direct is [{ Outcome.Kind: "damage" }],
                FightActionType.Ability => action.Skill?.Target switch
                {
                    AbilityTarget.SingleAlly => direct is [{ Outcome.Kind: "heal" }],
                    AbilityTarget.SingleEnemy => direct is [{ Outcome.Kind: "damage" }],
                    AbilityTarget.Self => direct is [{ Outcome.Kind: "defend" }],
                    _ => false,
                },
                _ => false,
            };
        }
    }
}
