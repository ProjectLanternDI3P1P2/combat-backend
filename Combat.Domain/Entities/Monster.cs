using Combat.Domain.Enums;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;

namespace Combat.Domain.Entities;

public class Monster
{
    public Guid Id { get; set; }

    public Guid DungeonRunId { get; set; }

    public Guid IdempotencyKey { get; set; }

    public Guid MonsterDefinitionId { get; set; }

    public string Name { get; set; } = string.Empty;

    public MonsterClass Class { get; set; }

    public int Level { get; set; }

    public int PlayerCount { get; set; }

    public string ImageUrl { get; set; } = string.Empty;

    public int BaseHealth { get; set; }

    public int BaseAttack { get; set; }

    public int BaseDefense { get; set; }

    public int BaseSpeed { get; set; }

    public MonsterDefinition MonsterDefinition { get; set; } = null!;

    public static Monster Create(
        MonsterDefinition definition,
        Guid dungeonRunId,
        Guid idempotencyKey,
        int floor,
        int playerCount,
        int floorStatPercent,
        int additionalPlayerStatMultiplier
    )
    {
        ArgumentNullException.ThrowIfNull(definition);

        // Generation requests carry no dungeon level: the monster is the one of NG+ 0.
        MonsterStats stats = MonsterStatsCalculator.Calculate(
            definition,
            floor,
            newGamePlus: 0,
            playerCount,
            floorStatPercent,
            newGamePlusStatPercent: 0,
            additionalPlayerStatMultiplier
        );

        return new Monster
        {
            Id = Guid.NewGuid(),
            DungeonRunId = dungeonRunId,
            IdempotencyKey = idempotencyKey,
            MonsterDefinitionId = definition.Id,
            Name = definition.Name,
            Class = definition.Class,
            Level = floor,
            PlayerCount = playerCount,
            ImageUrl = definition.ImageUrl,
            BaseHealth = stats.Health,
            BaseAttack = stats.Attack,
            BaseDefense = stats.Defense,
            BaseSpeed = stats.Speed,
        };
    }
}
