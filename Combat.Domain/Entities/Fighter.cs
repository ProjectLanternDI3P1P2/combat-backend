using Combat.Domain.Enums;
using Combat.Domain.Exceptions;
using Combat.Domain.ValueObjects;

namespace Combat.Domain.Entities;

/// <summary>
/// Temporary combat state of a participant. It starts as a copy of the data received
/// from the owning service and evolves during the fight without ever writing back to it.
/// </summary>
public sealed class Fighter
{
    private readonly List<FighterItem> _items;
    private readonly IReadOnlyList<FighterItem> _readOnlyItems;
    private readonly List<FighterEffect> _effects;
    private readonly IReadOnlyList<FighterEffect> _readOnlyEffects;

    private Fighter(
        Guid fighterId,
        FighterType type,
        Guid externalId,
        string name,
        int level,
        FighterInitialState initialState
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(level);
        ArgumentNullException.ThrowIfNull(initialState);

        FighterId = fighterId;
        Type = type;
        ExternalId = externalId;
        Name = name;
        Level = level;
        InitialState = initialState;
        Traits = initialState.Traits.Gear is { } gear
            ? initialState.Traits with
            {
                Gear = gear with { Powers = gear.Powers.Select(p => p with { }).ToArray() },
            }
            : initialState.Traits;

        CurrentHp = initialState.CurrentHp;
        CurrentMana = initialState.CurrentMana;
        Stats = initialState.Stats;
        _items = [.. initialState.Items];
        _readOnlyItems = _items.AsReadOnly();
        _effects = [.. initialState.Effects];
        _readOnlyEffects = _effects.AsReadOnly();
        State = CurrentHp == 0 ? FighterState.KnockedOut : FighterState.Active;
    }

    public Guid FighterId { get; }
    public FighterType Type { get; }

    /// <summary>Identifier of the participant in its owning service, e.g. the Player hero id.</summary>
    public Guid ExternalId { get; }

    /// <summary>Player who owns the hero and alone may act with it; null for a monster.</summary>
    public Guid? OwnerPlayerId { get; private set; }

    public string Name { get; }
    public int Level { get; }
    public FighterInitialState InitialState { get; }
    public bool IsFromMockedData { get; private init; }

    public int CurrentHp { get; private set; }
    public int MaxHp => InitialState.MaxHp;
    public int CurrentMana { get; private set; }
    public int MaxMana => InitialState.MaxMana;
    public FighterStats Stats { get; private set; }
    public CombatTraits Traits { get; private set; }

    internal PowerState EnsureGear()
    {
        if (Traits.Gear is null)
            Traits = Traits with { Gear = new PowerState() };
        return Traits.Gear;
    }

    public int CriticalChance =>
        !IsHero
            ? InitialState.CriticalChance
            : Math.Min(
                75,
                InitialState.CriticalChance
                    + (
                        Traits
                            .Gear?.Powers.Where(p =>
                                p.Operation
                                    is PowerOperation.NextCritical
                                        or PowerOperation.UnhurtCritical
                            )
                            .Sum(p => p.Amount * p.Stacks)
                        ?? 0
                    )
            );

    public int Defense =>
        EffectiveStat(ItemEffectKind.BuffDefense, Stats.Defense)
        + Stats.Defense
            * (
                Traits
                    .Gear?.Powers.Where(p => p.Operation == PowerOperation.Fortify)
                    .Sum(p => p.Stacks * p.Amount)
                ?? 0
            )
            / 100;

    public int AttackPower(bool spell, bool executing = false)
    {
        int value = spell ? Traits.MagicPower : Stats.Attack;
        if (!spell && !Traits.MagicalWeapon && Traits.Gear is { } gear)
            foreach (var power in gear.Powers)
                value += power.Operation switch
                {
                    PowerOperation.DefenseToAttack => Math.Min(12, Defense * power.Amount / 100),
                    PowerOperation.EnduranceToAttack => Math.Min(
                        10,
                        gear.Endurance * power.Amount / 100
                    ),
                    PowerOperation.Strength when power.RemainingTurns > 0 => power.Amount
                        * gear.StrengthScale
                        / 100,
                    _ => 0,
                };
        if (executing)
            value = (int)Math.Min(int.MaxValue, (long)value * (100 + Traits.Execution) / 100);
        return EffectiveStat(ItemEffectKind.BuffAttack, value);
    }

    // Validation, combat history and the player view must all quote the same cost.
    public IReadOnlyList<FighterAbility> Abilities
    {
        get
        {
            var abilities = InitialState.Abilities;
            if (
                CurrentMana * 4 >= MaxMana
                || Traits.Gear?.Powers.FirstOrDefault(p =>
                    p.Operation == PowerOperation.Reserve && !p.Spent
                )
                    is not { } reserve
            )
                return abilities;
            return abilities
                .Select(a =>
                    a.ManaCost <= 1
                        ? a
                        : new FighterAbility(
                            a.Code,
                            a.Name,
                            Math.Max(1, a.ManaCost - reserve.Amount),
                            a.TargetType,
                            a.Power
                        )
                )
                .ToArray();
        }
    }
    public IReadOnlyList<FighterItem> Items => _readOnlyItems;
    public IReadOnlyList<FighterEffect> Effects => _readOnlyEffects;
    public FighterState State { get; private set; }
    public bool IsKnockedOut => State == FighterState.KnockedOut;

    /// <summary>Codes a client uses to draw the fighter.</summary>
    public FighterVisual Visual { get; private init; } = null!; // Always set by the factories.

    /// <summary>Halves the damage taken until the fighter's next turn.</summary>
    public bool IsDefending { get; private set; }

    public bool IsHero => Type == FighterType.Hero;

    /// <summary>
    /// Turns of this hero passed by the clock in a row. Each one halves its next turn; an action
    /// of the player puts it back to zero (ADR-GLOB-014).
    /// </summary>
    public int ConsecutiveTimeouts { get; private set; }

    public void RecordTimeout() => ConsecutiveTimeouts++;

    public void ResetTimeouts() => ConsecutiveTimeouts = 0;

    public static Fighter CreateHero(
        Guid heroId,
        string name,
        int level,
        FighterInitialState initialState,
        bool isFromMockedData,
        FighterVisual? visual = null
    )
    {
        return new Fighter(Guid.NewGuid(), FighterType.Hero, heroId, name, level, initialState)
        {
            IsFromMockedData = isFromMockedData,
            Visual = visual ?? new FighterVisual(FighterVisual.HeroKind),
        };
    }

    /// <summary>Creates the temporary state of a monster generated for the combat.</summary>
    /// <param name="externalId">Id of the Dungeon mob the monster stands for.</param>
    public static Fighter CreateMonster(
        Guid externalId,
        string name,
        int level,
        FighterInitialState initialState,
        FighterVisual? visual = null
    )
    {
        return new Fighter(
            Guid.NewGuid(),
            FighterType.Monster,
            externalId,
            name,
            level,
            initialState
        )
        {
            IsFromMockedData = false,
            Visual = visual ?? new FighterVisual(FighterVisual.MonsterKind),
        };
    }

    /// <summary>Rebuilds a fighter from its persisted state.</summary>
    public static Fighter Rehydrate(FighterSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(snapshot.CurrentStats);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.CurrentHp);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.CurrentMana);

        if (snapshot.CurrentHp > snapshot.InitialState.MaxHp)
        {
            throw new ArgumentOutOfRangeException(
                nameof(snapshot),
                snapshot.CurrentHp,
                "Current HP cannot be greater than the maximum HP."
            );
        }

        if (snapshot.CurrentMana > snapshot.InitialState.MaxMana)
        {
            throw new ArgumentOutOfRangeException(
                nameof(snapshot),
                snapshot.CurrentMana,
                "Current mana cannot be greater than the maximum mana."
            );
        }

        var fighter = new Fighter(
            snapshot.FighterId,
            snapshot.Type,
            snapshot.ExternalId,
            snapshot.Name,
            snapshot.Level,
            snapshot.InitialState
        )
        {
            IsFromMockedData = snapshot.IsFromMockedData,
            Visual = snapshot.Visual
                ?? new FighterVisual(
                    snapshot.Type == FighterType.Hero
                        ? FighterVisual.HeroKind
                        : FighterVisual.MonsterKind
                ),
            CurrentHp = snapshot.CurrentHp,
            CurrentMana = snapshot.CurrentMana,
            Stats = snapshot.CurrentStats,
            OwnerPlayerId = snapshot.OwnerPlayerId,
            ConsecutiveTimeouts = snapshot.ConsecutiveTimeouts,
        };

        fighter.State = snapshot.CurrentHp == 0 ? FighterState.KnockedOut : snapshot.State;
        fighter.IsDefending = snapshot.IsDefending && !fighter.IsKnockedOut;

        if (snapshot.Items is not null)
        {
            fighter._items.Clear();
            fighter._items.AddRange(snapshot.Items);
        }

        if (snapshot.Effects is not null)
        {
            fighter._effects.Clear();
            fighter._effects.AddRange(snapshot.Effects);
        }

        return fighter;
    }

    public void AssignOwner(Guid playerId)
    {
        if (!IsHero)
        {
            throw new InvalidFighterOperationException(FighterId, "only a hero has an owner.");
        }

        ArgumentOutOfRangeException.ThrowIfEqual(playerId, Guid.Empty);
        OwnerPlayerId = playerId;
    }

    /// <returns>The HP actually lost.</returns>
    public int TakeDamage(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        EnsureActive();

        int lostHp = Math.Min(amount, CurrentHp);
        CurrentHp -= lostHp;

        if (CurrentHp == 0)
        {
            State = FighterState.KnockedOut;
            IsDefending = false;
        }

        return lostHp;
    }

    /// <returns>The HP actually recovered, never above MaxHp.</returns>
    public int Heal(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        EnsureActive();

        int recoveredHp = Math.Min(amount, MaxHp - CurrentHp);
        CurrentHp += recoveredHp;

        return recoveredHp;
    }

    public void SpendMana(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        EnsureActive();

        if (amount > CurrentMana)
        {
            throw new InvalidFighterOperationException(FighterId, "not enough mana.");
        }

        CurrentMana -= amount;
    }

    /// <returns>The mana actually recovered, never above MaxMana.</returns>
    public int RestoreMana(int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        EnsureActive();

        int recoveredMana = Math.Min(amount, MaxMana - CurrentMana);
        CurrentMana += recoveredMana;

        return recoveredMana;
    }

    public void ChangeStats(FighterStats stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        EnsureActive();

        Stats = stats;
    }

    public void ConsumeItem(Guid itemId, int? remainingQuantity = null)
    {
        EnsureActive();

        int index = _items.FindIndex(item => item.ItemId == itemId);
        if (index < 0)
        {
            throw new InvalidFighterOperationException(
                FighterId,
                $"item '{itemId}' is not in the combat inventory."
            );
        }

        FighterItem item = _items[index];
        if (item.Quantity == 0)
        {
            throw new InvalidFighterOperationException(FighterId, $"item '{itemId}' is depleted.");
        }

        _items[index] = new FighterItem(
            item.ItemId,
            item.Name,
            item.Category,
            remainingQuantity ?? item.Quantity - 1,
            item.Effects
        )
        {
            DefinitionId = item.DefinitionId,
        };
    }

    public void AddItemEffect(string name, ItemEffect effect, int? sourceEffectSeq = null)
    {
        int duration = Traits.BuffDuration(effect.Turns);
        int turns = effect.Kind == ItemEffectKind.RegenHp ? duration : duration + 1;
        _effects.Add(
            new FighterEffect(Guid.NewGuid(), name, FighterEffectKind.Buff, turns, effect)
            {
                SourceEffectSeq = sourceEffectSeq,
            }
        );
    }

    public void Weaken()
    {
        // Effects tick at the start of the target's turn. Refresh instead of stacking.
        _effects.RemoveAll(effect => effect.AttackPenaltyPercent > 0);
        _effects.Add(
            new FighterEffect(
                Guid.NewGuid(),
                "Weakened (−10% attack)",
                FighterEffectKind.Debuff,
                2 + 1
            )
            {
                AttackPenaltyPercent = 10,
            }
        );
    }

    public int EffectiveStat(ItemEffectKind kind, int basis)
    {
        long value =
            basis
            + _effects
                .Where(effect => effect.ItemEffect?.Kind == kind)
                .Sum(effect => (long)effect.ItemEffect!.Amount(basis));
        if (kind == ItemEffectKind.BuffAttack)
            value -= _effects.Sum(effect => (long)basis * effect.AttackPenaltyPercent / 100);
        return (int)Math.Clamp(value, 0, int.MaxValue);
    }

    public IEnumerable<FighterEffect> TickItemEffects()
    {
        for (int index = _effects.Count - 1; index >= 0; index--)
        {
            FighterEffect effect = _effects[index];
            if (effect.ItemEffect is null && effect.AttackPenaltyPercent == 0)
                continue;
            if (effect.RemainingTurns <= 1)
                _effects.RemoveAt(index);
            else
                _effects[index] = effect with { RemainingTurns = effect.RemainingTurns - 1 };
            yield return effect;
        }
    }

    public void StartDefending()
    {
        EnsureActive();
        IsDefending = true;
    }

    public void StopDefending() => IsDefending = false;

    public FighterItem? FindItem(Guid itemId) => _items.Find(item => item.ItemId == itemId);

    private void EnsureActive()
    {
        if (IsKnockedOut)
        {
            throw new InvalidFighterOperationException(FighterId, "the fighter is knocked out.");
        }
    }
}
