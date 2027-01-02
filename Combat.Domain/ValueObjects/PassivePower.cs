namespace Combat.Domain.ValueObjects;

// Both the prescription and its counters belong to the fight snapshot. No live catalogue lookup.
public enum PowerTrigger
{
    Passive,
    CombatStart,
    TurnStart,
    TurnEnd,
    Attack,
    Hit,
    Critical,
    Kill,
    Block,
    Dodge,
    DamageTaken,
    SpellCast,
    ManaSpent,
    Heal,
    LowHp,
    FatalDamage,
    LifeSteal,
    Thorns,
    Defend,
    CriticalStrike,
    Cast,
}

public enum PowerOperation
{
    Barrier,
    OverhealBarrier,
    SpellDamage,
    NextCritical,
    Regeneration,
    Ricochet,
    UnhurtCritical,
    RecoverHealth,
    DefenseToAttack,
    Fortify,
    Shockwave,
    LastStand,
    ThornCritical,
    Strength,
    Explosion,
    BloodPrice,
    HighMana,
    EnduranceToAttack,
    RestoreMana,
    Weaken,
    AllyBarrier,
    AttackDamage,
    Retaliate,
    WoundedDamage,
    WardParty,
    HealParty,
    MissingHealth,
    NextGuard,
    NextAttack,
    UnhurtAccuracy,
    GuardThorns,
    DesperateAttack,
    CriticalBoost,
    ManaRefund,
    EmergencyGuard,
    Reserve,
}

public sealed record PassivePower(
    string Code,
    string Name,
    string Description,
    PowerTrigger Trigger,
    PowerOperation Operation,
    int Amount,
    int Threshold = 1,
    int CooldownRounds = 0,
    int ChancePercent = 100,
    int Duration = 0,
    int MaxStacks = 1
)
{
    public int Charges { get; set; }
    public int Stacks { get; set; }
    public int ReadyRound { get; set; }
    public int RemainingTurns { get; set; }
    public bool Spent { get; set; }
    public int LastTurn { get; set; } = -1;
}

public sealed record PowerState
{
    public PassivePower[] Powers { get; init; } = [];
    public int Barrier { get; set; }
    public bool HadTurn { get; set; }
    public bool Hurt { get; set; }
    public int Endurance { get; init; }
    public int StrengthScale { get; init; } = 100;
}
