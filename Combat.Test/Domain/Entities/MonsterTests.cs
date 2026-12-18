using Combat.Domain.Entities;
using Combat.Domain.Enums;
using FluentAssertions;

namespace Combat.Test.Domain.Entities;

public sealed class MonsterTests
{
    [Theory]
    [InlineData(1, 1, 7, 1, 10, 12, 8, 6)]
    [InlineData(5, 3, 7, 1, 38, 46, 31, 23)]
    [InlineData(40, 1, 7, 1, 37, 45, 30, 22)]
    [InlineData(1, 4, 7, 1, 40, 48, 32, 24)]
    [InlineData(3, 2, 10, 2, 36, 43, 29, 22)]
    public void Create_AppliesFloorAndPartyScalingToEachStat(
        int floor,
        int playerCount,
        int floorStatPercent,
        int additionalPlayerStatMultiplier,
        int health,
        int attack,
        int defense,
        int speed
    )
    {
        Monster monster = Monster.Create(
            Definition(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            floor,
            playerCount,
            floorStatPercent,
            additionalPlayerStatMultiplier
        );

        monster.Level.Should().Be(floor);
        monster.PlayerCount.Should().Be(playerCount);
        monster.BaseHealth.Should().Be(health);
        monster.BaseAttack.Should().Be(attack);
        monster.BaseDefense.Should().Be(defense);
        monster.BaseSpeed.Should().Be(speed);
    }

    [Fact]
    public void Create_CopiesDefinitionWithoutChangingItsBaseStats()
    {
        MonsterDefinition definition = Definition();
        Guid runId = Guid.NewGuid();
        Guid key = Guid.NewGuid();

        Monster monster = Monster.Create(definition, runId, key, 5, 3, 7, 1);

        monster.Id.Should().NotBeEmpty();
        monster.DungeonRunId.Should().Be(runId);
        monster.IdempotencyKey.Should().Be(key);
        monster.MonsterDefinitionId.Should().Be(definition.Id);
        monster.Name.Should().Be(definition.Name);
        monster.Class.Should().Be(definition.Class);
        monster.ImageUrl.Should().Be(definition.ImageUrl);
        definition.BaseHealth.Should().Be(10);
        definition.BaseAttack.Should().Be(12);
        definition.BaseDefense.Should().Be(8);
        definition.BaseSpeed.Should().Be(6);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void Create_InvalidFloorOrPlayerCount_RejectsTheRequest(int floor, int playerCount)
    {
        Action act = () =>
            Monster.Create(Definition(), Guid.NewGuid(), Guid.NewGuid(), floor, playerCount, 7, 1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Create_StatsExceedIntegerRange_ThrowsInsteadOfWrapping()
    {
        MonsterDefinition definition = Definition();
        definition.BaseHealth = int.MaxValue;

        Action act = () => Monster.Create(definition, Guid.NewGuid(), Guid.NewGuid(), 1, 2, 7, 1);

        act.Should().Throw<OverflowException>();
    }

    private static MonsterDefinition Definition() =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = "Test monster",
            Class = MonsterClass.Ordinary,
            ImageUrl = "/assets/monsters/test.png",
            BaseHealth = 10,
            BaseAttack = 12,
            BaseDefense = 8,
            BaseSpeed = 6,
        };
}
