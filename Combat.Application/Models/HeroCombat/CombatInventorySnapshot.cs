namespace Combat.Application.Models.HeroCombat;

/// <summary>Inventory data owned by the Rewards service and strictly needed during a combat.</summary>
public sealed record CombatInventorySnapshot
{
    public Combat.Domain.ValueObjects.FighterWeapon? ActiveWeapon { get; init; }

    /// <summary>Modifiers of every equipped item, the active weapon included.</summary>
    public IReadOnlyList<Combat.Domain.ValueObjects.StatModifier> StatModifiers { get; init; } = [];
    public IReadOnlyList<Combat.Domain.ValueObjects.FighterEquipmentItem>? Equipment { get; init; }
    public IReadOnlyList<Combat.Domain.ValueObjects.PassivePower> Powers { get; init; } = [];
    public required Guid HeroId { get; init; }
    public required IReadOnlyCollection<CombatInventoryItem> Items { get; init; }

    /// <summary>True when the data comes from the local mock instead of the Rewards service.</summary>
    public bool IsMocked { get; init; }
}
