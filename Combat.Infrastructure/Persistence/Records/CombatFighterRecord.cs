using Combat.Domain.Enums;

namespace Combat.Infrastructure.Persistence.Records;

/// <summary>Persisted representation of the temporary state of a combat participant.</summary>
public sealed class CombatFighterRecord
{
    public Guid FighterId { get; set; }
    public Guid CombatId { get; set; }

    /// <summary>Position in the combat: breaks initiative ties the same way after a reload.</summary>
    public int Order { get; set; }
    public FighterType Type { get; set; }
    public Guid ExternalId { get; set; }
    public Guid? MonsterDefinitionId { get; set; }
    public MonsterClass? MonsterClass { get; set; }

    /// <summary>Player who owns a hero; null for a monster.</summary>
    public Guid? OwnerPlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Level { get; set; }
    public bool IsFromMockedData { get; set; }

    public int CurrentHp { get; set; }
    public int MaxHp { get; set; }
    public int CurrentMana { get; set; }
    public int MaxMana { get; set; }
    public int Attack { get; set; }
    public int Defense { get; set; }
    public int Speed { get; set; }
    public FighterState State { get; set; }

    public int InitialCurrentHp { get; set; }
    public int InitialMaxHp { get; set; }
    public int InitialCurrentMana { get; set; }
    public int InitialMaxMana { get; set; }
    public int InitialAttack { get; set; }
    public int InitialDefense { get; set; }
    public int InitialSpeed { get; set; }

    /// <summary>Stats before the modifiers of the equipment; the Initial ones include them.</summary>
    public int BaseAttack { get; set; }
    public int BaseDefense { get; set; }
    public int BaseSpeed { get; set; }
    public string? TraitsJson { get; set; }
    public int CriticalChance { get; set; }
    public string StatModifiersJson { get; set; } = "[]";

    public string AbilitiesJson { get; set; } = "[]";
    public string ItemsJson { get; set; } = "[]";
    public string EffectsJson { get; set; } = "[]";
    public bool IsDefending { get; set; }
    public int ConsecutiveTimeouts { get; set; }
    public string? ActiveWeaponJson { get; set; }
    public string VisualJson { get; set; } = "{}";
}
