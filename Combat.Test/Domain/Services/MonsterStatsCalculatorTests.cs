using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using FluentAssertions;

namespace Combat.Test.Domain.Services;

public sealed class MonsterStatsCalculatorTests
{
    private const int FloorStatPercent = 7;
    private const int NewGamePlusStatPercent = 20;
    private const int AdditionalPlayerStatMultiplier = 1;

    [Theory]
    [InlineData(1, 0, 1, 22, 12, 6, 9)]
    [InlineData(4, 0, 1, 27, 15, 7, 11)]
    [InlineData(4, 1, 1, 32, 17, 9, 13)]
    [InlineData(1, 0, 2, 44, 24, 12, 18)]
    [InlineData(4, 1, 2, 64, 35, 17, 26)]
    public void Calculate_CaveGoblin_GrowsByFloorNewGamePlusAndParty(
        int floor,
        int newGamePlus,
        int playerCount,
        int health,
        int attack,
        int defense,
        int speed
    )
    {
        MonsterStats stats = Calculate(Definition(22, 12, 6, 9), floor, newGamePlus, playerCount);

        stats.Should().Be(new MonsterStats(health, attack, defense, speed));
    }

    [Fact]
    public void Calculate_HalfwayValue_RoundsAwayFromZero()
    {
        // 150 x 1.07 = 160.5: banker's rounding would give 160.
        MonsterStats stats = Calculate(Definition(150, 150, 150, 150), 2, 0, 1);

        stats.Health.Should().Be(161);
    }

    [Fact]
    public void Calculate_ZeroBaseStat_GivesAtLeastOne()
    {
        MonsterStats stats = Calculate(Definition(10, 0, 0, 0), 1, 0, 1);

        (stats.Attack, stats.Defense, stats.Speed).Should().Be((1, 1, 1));
    }

    private static MonsterStats Calculate(
        MonsterDefinition definition,
        int floor,
        int newGamePlus,
        int playerCount
    ) =>
        MonsterStatsCalculator.Calculate(
            definition,
            floor,
            newGamePlus,
            playerCount,
            FloorStatPercent,
            NewGamePlusStatPercent,
            AdditionalPlayerStatMultiplier
        );

    private static MonsterDefinition Definition(int health, int attack, int defense, int speed) =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = "Cave Goblin",
            Class = MonsterClass.Ordinary,
            ImageUrl = "/assets/monsters/cave-goblin.png",
            BaseHealth = health,
            BaseAttack = attack,
            BaseDefense = defense,
            BaseSpeed = speed,
        };
}
