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
        FighterInitialState initialState,
        bool isFromMockedData,
        FighterVisual visual
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(level);
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(visual);

        FighterId = fighterId;
        Type = type;
        ExternalId = externalId;
        Name = name;
        Level = level;
        InitialState = initialState;
        IsFromMockedData = isFromMockedData;
        Visual = visual;

        CurrentHp = initialState.CurrentHp;
        CurrentMana = initialState.CurrentMana;
        Stats = initialState.Stats;
        Abilities = initialState.Abilities;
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

    public string Name { get; }
    public int Level { get; }
    public FighterInitialState InitialState { get; }
    public bool IsFromMockedData { get; }

    public int CurrentHp { get; private set; }
    public int MaxHp => InitialState.MaxHp;
    public int CurrentMana { get; private set; }
    public int MaxMana => InitialState.MaxMana;
    public FighterStats Stats { get; private set; }
    public IReadOnlyList<FighterAbility> Abilities { get; }
    public IReadOnlyList<FighterItem> Items => _readOnlyItems;
    public IReadOnlyList<FighterEffect> Effects => _readOnlyEffects;
    public FighterState State { get; private set; }
    public bool IsKnockedOut => State == FighterState.KnockedOut;

    /// <summary>Codes a client uses to draw the fighter.</summary>
    public FighterVisual Visual { get; }

    /// <summary>Halves the damage taken until the fighter's next turn.</summary>
    public bool IsDefending { get; private set; }

    public bool IsHero => Type == FighterType.Hero;

    public static Fighter CreateHero(
        Guid heroId,
        string name,
        int level,
        FighterInitialState initialState,
        bool isFromMockedData,
        FighterVisual? visual = null
    )
    {
        return new Fighter(
            Guid.NewGuid(),
            FighterType.Hero,
            heroId,
            name,
            level,
            initialState,
            isFromMockedData,
            visual ?? new FighterVisual(FighterVisual.HeroKind)
        );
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
            initialState,
            isFromMockedData: false,
            visual ?? new FighterVisual(FighterVisual.MonsterKind)
        );
    }

    /// <summary>Rebuilds a fighter from its persisted state.</summary>
    public static Fighter Rehydrate(
        Guid fighterId,
        FighterType type,
        Guid externalId,
        string name,
        int level,
        FighterInitialState initialState,
        bool isFromMockedData,
        int currentHp,
        int currentMana,
        FighterStats currentStats,
        FighterState state,
        IEnumerable<FighterEffect>? effects = null,
        FighterVisual? visual = null,
        bool isDefending = false,
        IEnumerable<FighterItem>? items = null
    )
    {
        ArgumentNullException.ThrowIfNull(currentStats);
        ArgumentOutOfRangeException.ThrowIfNegative(currentHp);
        ArgumentOutOfRangeException.ThrowIfNegative(currentMana);

        if (currentHp > initialState.MaxHp)
        {
            throw new ArgumentOutOfRangeException(
                nameof(currentHp),
                "Current HP cannot be greater than the maximum HP."
            );
        }

        if (currentMana > initialState.MaxMana)
        {
            throw new ArgumentOutOfRangeException(
                nameof(currentMana),
                "Current mana cannot be greater than the maximum mana."
            );
        }

        var fighter = new Fighter(
            fighterId,
            type,
            externalId,
            name,
            level,
            initialState,
            isFromMockedData,
            visual
                ?? new FighterVisual(
                    type == FighterType.Hero ? FighterVisual.HeroKind : FighterVisual.MonsterKind
                )
        )
        {
            CurrentHp = currentHp,
            CurrentMana = currentMana,
            Stats = currentStats,
        };

        fighter.State = currentHp == 0 ? FighterState.KnockedOut : state;
        fighter.IsDefending = isDefending && !fighter.IsKnockedOut;

        if (items is not null)
        {
            fighter._items.Clear();
            fighter._items.AddRange(items);
        }

        if (effects is not null)
        {
            fighter._effects.Clear();
            fighter._effects.AddRange(effects);
        }

        return fighter;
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
        );
    }

    public void AddItemEffect(string name, ItemEffect effect)
    {
        int turns = effect.Kind == ItemEffectKind.RegenHp ? effect.Turns : effect.Turns + 1;
        _effects.Add(
            new FighterEffect(Guid.NewGuid(), name, FighterEffectKind.Buff, turns, effect)
        );
    }

    public int EffectiveStat(ItemEffectKind kind, int basis) =>
        (int)
            Math.Min(
                int.MaxValue,
                basis
                    + _effects
                        .Where(effect => effect.ItemEffect?.Kind == kind)
                        .Sum(effect => (long)effect.ItemEffect!.Amount(basis))
            );

    public IEnumerable<FighterEffect> TickItemEffects()
    {
        for (int index = _effects.Count - 1; index >= 0; index--)
        {
            FighterEffect effect = _effects[index];
            if (effect.ItemEffect is null)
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
