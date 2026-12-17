using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;

namespace Combat.Domain.Entities;

public class MonsterDefinition
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public MonsterClass Class { get; set; }

    public string ImageUrl { get; set; } = string.Empty;

    public int BaseHealth { get; set; }

    public int BaseAttack { get; set; }

    public int BaseDefense { get; set; }

    public int BaseSpeed { get; set; }

    /// <summary>Chance, in percent, that a blow of the monster is critical. It never scales.</summary>
    public int CriticalChance { get; set; } = FighterInitialState.DefaultCriticalChance;
}
