using Combat.Domain.Enums;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;

namespace Combat.Domain.Entities;

public sealed partial class CombatInstance
{
    // One cast/attack can damage multiple targets. All share this action's bonuses.
    private int _damageBonus;
    private int _regenerationBonus;

    private static int ConsumeBonus(Fighter owner, PowerOperation operation)
    {
        if (owner.Traits.Gear is not { } gear)
            return 0;
        int bonus = 0;
        foreach (var power in gear.Powers)
        {
            if (power.Operation != operation || power.Stacks == 0)
                continue;
            bonus += power.Amount;
            power.Stacks = 0;
        }
        return bonus;
    }

    private void EndAction(Fighter actor)
    {
        _damageBonus = _regenerationBonus = 0;
        if (actor.Traits.Gear is not { } gear)
            return;
        // A buff gained during an action starts counting on the next owner turn.
        foreach (var power in gear.Powers)
            if (power.RemainingTurns > 0 && power.LastTurn != Turn)
                power.RemainingTurns--;
    }

    private static void ConsumeAim(Fighter actor)
    {
        if (actor.Traits.Gear is not { } gear)
            return;
        foreach (var power in gear.Powers)
            if (power.Operation is PowerOperation.NextCritical or PowerOperation.UnhurtCritical)
                power.Stacks = 0;
    }

    private void StartHeroTurn(Fighter hero, List<FightEvent> events, IDice dice)
    {
        if (hero.Traits.Gear is not { } gear)
            return;
        foreach (var power in gear.Powers)
            if (power.Operation == PowerOperation.GuardThorns)
                power.RemainingTurns = 0;
        Trigger(hero, PowerTrigger.TurnStart, events, dice);
        gear.HadTurn = true;
        gear.Hurt = false;
    }

    // Only primary events enter this dispatcher. Secondary damage never enters Strike, steals
    // life, counts towards another threshold or procs another item on the same kill.
    private void Trigger(
        Fighter owner,
        PowerTrigger trigger,
        List<FightEvent> events,
        IDice dice,
        Fighter? other = null,
        int value = 0
    )
    {
        if (owner.IsKnockedOut || owner.Traits.Gear is not { } gear)
            return;
        foreach (var p in gear.Powers)
        {
            if (p.Trigger != trigger || p.Spent || p.ReadyRound > Round || p.LastTurn == Turn)
                continue;
            if (
                p.Operation == PowerOperation.Regeneration
                && (other is not null || owner.Traits.HpRegen == 0)
            )
                continue;
            if (
                p.Operation is PowerOperation.UnhurtCritical or PowerOperation.UnhurtAccuracy
                && (!gear.HadTurn || gear.Hurt)
            )
                continue;
            if (
                p.Operation == PowerOperation.HighMana
                && (owner.MaxMana == 0 || owner.CurrentMana * 2 < owner.MaxMana)
            )
                continue;
            if (p.Operation == PowerOperation.WoundedDamage && owner.CurrentHp * 2 >= owner.MaxHp)
                continue;
            if (
                p.Operation == PowerOperation.BloodPrice
                && (
                    owner.CurrentHp * 100 <= owner.MaxHp * 30
                    || owner.CurrentHp <= Percent(owner.MaxHp, 2)
                )
            )
                continue;
            if (
                p.Operation is PowerOperation.DesperateAttack or PowerOperation.EmergencyGuard
                && HpPercent(owner) >= 40
            )
                continue;
            if (p.Operation == PowerOperation.MissingHealth && owner.CurrentHp == owner.MaxHp)
                continue;
            if (p.Operation == PowerOperation.Fortify && p.Stacks >= p.MaxStacks)
                continue;
            if (p.Operation == PowerOperation.OverhealBarrier && value <= 0)
                continue;
            if (p.Operation == PowerOperation.Weaken && other is not { IsKnockedOut: false })
                continue;
            if (
                p.Operation == PowerOperation.RestoreMana
                && (owner.CurrentMana == owner.MaxMana || Round > 6)
            )
                continue;
            if (
                p.Operation == PowerOperation.RecoverHealth
                && (owner.CurrentHp == owner.MaxHp || Round > 6)
            )
                continue;
            if (
                p.Operation is PowerOperation.Shockwave or PowerOperation.Explosion
                && Standing(FighterType.Monster).Count == 0
            )
                continue;
            if (
                p.Operation == PowerOperation.Ricochet
                && !Standing(FighterType.Monster).Any(m => m != other)
            )
                continue;
            p.LastTurn = Turn;
            if (p.ChancePercent < 100 && !dice.Chance(p.ChancePercent))
                continue;
            p.Charges += trigger == PowerTrigger.ManaSpent ? value : 1;
            if (p.Charges < p.Threshold)
                continue;
            // Mana cycle is proportional to the actual cost paid, even across a double threshold.
            int units = p.Operation == PowerOperation.ManaRefund ? p.Charges / p.Threshold : 1;
            p.Charges = Math.Min(p.Threshold - 1, p.Charges - units * p.Threshold);
            p.ReadyRound = Round + p.CooldownRounds;
            Record(events, FightEventType.PowerActivated, owner, owner, label: p.Name);
            switch (p.Operation)
            {
                case PowerOperation.Reserve:
                case PowerOperation.LastStand:
                    p.Spent = true;
                    break;
                case PowerOperation.EmergencyGuard:
                    p.Spent = true;
                    Shield(owner, Percent(owner.MaxHp, p.Amount));
                    break;
                case PowerOperation.Barrier:
                    Shield(owner, Percent(owner.MaxHp, p.Amount));
                    if (trigger == PowerTrigger.LowHp)
                        p.Spent = true;
                    break;
                case PowerOperation.WardParty:
                    foreach (var ally in Standing(FighterType.Hero))
                        Shield(ally, Percent(ally.MaxHp, p.Amount), p.Amount);
                    break;
                case PowerOperation.OverhealBarrier:
                    Shield(owner, value, p.Amount);
                    break;
                case PowerOperation.AllyBarrier:
                    Shield(other!, Percent(other!.MaxHp, p.Amount));
                    break;
                case PowerOperation.MissingHealth:
                    PowerEffect(
                        owner,
                        owner,
                        p,
                        "heal",
                        Percent(owner.MaxHp - owner.CurrentHp, p.Amount),
                        events
                    );
                    break;
                case PowerOperation.GuardThorns:
                    p.RemainingTurns = 1;
                    break;
                case PowerOperation.UnhurtAccuracy:
                case PowerOperation.NextAttack:
                case PowerOperation.CriticalBoost:
                case PowerOperation.NextGuard:
                case PowerOperation.NextCritical:
                case PowerOperation.UnhurtCritical:
                case PowerOperation.Fortify:
                    p.Stacks = Math.Min(p.MaxStacks, p.Stacks + 1);
                    break;
                case PowerOperation.Strength:
                    p.RemainingTurns = p.Duration;
                    break;
                case PowerOperation.Regeneration:
                    _regenerationBonus += p.Amount;
                    break;
                case PowerOperation.BloodPrice:
                    PowerEffect(owner, owner, p, "damage", Percent(owner.MaxHp, 2), events);
                    _damageBonus += p.Amount;
                    break;
                case PowerOperation.SpellDamage:
                case PowerOperation.AttackDamage:
                case PowerOperation.HighMana:
                case PowerOperation.DesperateAttack:
                case PowerOperation.WoundedDamage:
                    _damageBonus += p.Amount;
                    break;
                case PowerOperation.Weaken:
                    other!.Weaken();
                    break;
                case PowerOperation.RecoverHealth:
                    PowerEffect(owner, owner, p, "heal", Percent(owner.MaxHp, p.Amount), events);
                    break;
                case PowerOperation.HealParty:
                    foreach (
                        var ally in Standing(FighterType.Hero).Where(a => a.CurrentHp < a.MaxHp)
                    )
                        PowerEffect(owner, ally, p, "heal", Percent(ally.MaxHp, p.Amount), events);
                    break;
                case PowerOperation.ManaRefund:
                case PowerOperation.RestoreMana:
                    PowerEffect(owner, owner, p, "mana", p.Amount * units, events);
                    break;
                case PowerOperation.Retaliate:
                    if (other is { IsKnockedOut: false })
                        PowerEffect(
                            owner,
                            other,
                            p,
                            "damage",
                            Percent(owner.Defense, p.Amount),
                            events
                        );
                    break;
                case PowerOperation.Ricochet:
                    var second = Standing(FighterType.Monster).First(m => m != other);
                    PowerEffect(owner, second, p, "damage", Percent(value, p.Amount), events);
                    break;
                case PowerOperation.Shockwave:
                case PowerOperation.Explosion:
                    int basis =
                        p.Operation == PowerOperation.Explosion
                            ? owner.Traits.MagicPower
                            : owner.AttackPower(false);
                    foreach (var enemy in Standing(FighterType.Monster))
                        PowerEffect(owner, enemy, p, "damage", Percent(basis, p.Amount), events);
                    break;
            }
        }
    }

    private static int Percent(int basis, int rate) => Math.Max(1, basis * rate / 100);

    private static void Shield(Fighter target, int amount, int cap = 20)
    {
        var gear = target.EnsureGear();
        gear.Barrier = Math.Max(
            gear.Barrier,
            Math.Min(Percent(target.MaxHp, cap), gear.Barrier + amount)
        );
    }

    private int Incoming(Fighter target, int damage, List<FightEvent> events, IDice dice)
    {
        if (target.Traits.Gear is not { } gear)
            return target.TakeDamage(damage);
        foreach (var guard in gear.Powers)
        {
            if (guard.Operation != PowerOperation.NextGuard || guard.Stacks == 0)
                continue;
            guard.Stacks = 0;
            damage = Math.Max(1, damage * (100 - guard.Amount) / 100);
        }
        int absorbed = Math.Min(gear.Barrier, damage);
        if (absorbed > 0)
        {
            gear.Barrier -= absorbed;
            damage -= absorbed;
            Record(events, FightEventType.PowerActivated, target, target, absorbed, "Barrier");
        }
        if (
            damage >= target.CurrentHp
            && gear.Powers.FirstOrDefault(p => p.Operation == PowerOperation.LastStand && !p.Spent)
                is { } rescue
        )
        {
            Trigger(target, PowerTrigger.FatalDamage, events, dice);
            if (rescue.Spent)
                damage = target.CurrentHp - 1;
        }
        if (damage > 0)
            gear.Hurt = true;
        return target.TakeDamage(damage);
    }

    private void PowerEffect(
        Fighter owner,
        Fighter target,
        PassivePower power,
        string kind,
        int amount,
        List<FightEvent> events
    )
    {
        var before = EffectState.Of(target);
        var (type, applied) = kind switch
        {
            "heal" => (FightEventType.Healed, target.Heal(amount)),
            "mana" => (FightEventType.ManaRestored, target.RestoreMana(amount)),
            "damage" => (FightEventType.Damaged, target.TakeDamage(amount)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        History?.Observe(
            target,
            before,
            new EffectOutcome(kind, "power_" + power.Code, applied)
            {
                PowerOwnerId = owner.FighterId,
                RawAmount = amount,
                HealPotential = kind == "heal" ? amount : null,
                BeforeGuard = kind == "damage" ? amount : null,
                AfterDefense = kind == "damage" ? amount : null,
            },
            Turn
        );
        Record(events, type, owner, target, applied, power.Name);
        if (target.IsKnockedOut)
            Record(events, FightEventType.KnockedOut, owner, target);
    }
}
