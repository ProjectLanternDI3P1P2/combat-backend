namespace Combat.Domain.ValueObjects;

/// <summary>
/// Values received when the fighter entered the combat. Never modified afterwards,
/// so the combat can always compare the current state with its starting point.
/// </summary>
public sealed record FighterInitialState
{
    /// <summary>Critical chance, in percent, of a fighter that has none of its own.</summary>
    public const int DefaultCriticalChance = 10;

    /// <summary>The selected type is frozen when this monster joins the combat.</summary>
    public Guid? MonsterDefinitionId { get; init; }
    public Enums.MonsterClass? MonsterClass { get; init; }

    public FighterInitialState(
        int currentHp,
        int maxHp,
        int currentMana,
        int maxMana,
        FighterStats stats,
        IEnumerable<FighterAbility> abilities,
        IEnumerable<FighterItem> items
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxHp);
        ArgumentOutOfRangeException.ThrowIfNegative(currentHp);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(currentHp, maxHp);
        ArgumentOutOfRangeException.ThrowIfNegative(maxMana);
        ArgumentOutOfRangeException.ThrowIfNegative(currentMana);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(currentMana, maxMana);
        ArgumentNullException.ThrowIfNull(stats);

        CurrentHp = currentHp;
        MaxHp = maxHp;
        CurrentMana = currentMana;
        MaxMana = maxMana;
        Stats = stats;
        BaseStats = stats;
        // Copied and wrapped so that neither the caller nor a consumer can alter the initial values.
        Abilities = abilities.ToList().AsReadOnly();
        Items = items.ToList().AsReadOnly();
    }

    public CombatTraits Traits { get; init; } = new();
    public FighterWeapon? ActiveWeapon { get; init; }

    /// <summary>Chance, in percent, that a blow of the fighter is critical.</summary>
    public int CriticalChance { get; init; } = DefaultCriticalChance;

    public int CurrentHp { get; }
    public int MaxHp { get; }
    public int CurrentMana { get; }
    public int MaxMana { get; }

    /// <summary>Stats the fighter enters the combat with, every modifier applied.</summary>
    public FighterStats Stats { get; }

    /// <summary>Stats before any modifier; the same as <see cref="Stats"/> when there is none.</summary>
    public FighterStats BaseStats { get; init; }

    /// <summary>What turned <see cref="BaseStats"/> into <see cref="Stats"/>.</summary>
    public IReadOnlyList<StatModifier> StatModifiers
    {
        get;
        init => field = value.ToList().AsReadOnly();
    } = [];

    public IReadOnlyList<FighterAbility> Abilities { get; }
    public IReadOnlyList<FighterItem> Items { get; }

    /// <summary>Copied and wrapped so that neither the caller nor a consumer can alter the initial values.</summary>
    public IReadOnlyList<FighterEffect> Effects
    {
        get;
        init => field = value.ToList().AsReadOnly();
    } = [];
}
