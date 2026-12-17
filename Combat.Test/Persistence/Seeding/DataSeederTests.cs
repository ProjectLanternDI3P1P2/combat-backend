using Combat.Domain.Enums;
using Combat.Infrastructure.Persistence;
using Combat.Infrastructure.Persistence.Seeding;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Combat.Test.Persistence.Seeding;

public sealed class DataSeederTests
{
    [Fact]
    public async Task SeedAsync_AddsThreeDefinitionsForEachMonsterClassOnlyOnce()
    {
        await using CombatDbContext context = CreateInMemoryDbContext();

        await DataSeeder.SeedAsync(context, TestContext.Current.CancellationToken);
        await DataSeeder.SeedAsync(context, TestContext.Current.CancellationToken);

        context.MonsterDefinitions.Should().HaveCount(9);
        context
            .MonsterDefinitions.Count(definition => definition.Class == MonsterClass.Ordinary)
            .Should()
            .Be(3);
        context
            .MonsterDefinitions.Count(definition => definition.Class == MonsterClass.SubBoss)
            .Should()
            .Be(3);
        context
            .MonsterDefinitions.Count(definition => definition.Class == MonsterClass.Boss)
            .Should()
            .Be(3);
        context
            .MonsterDefinitions.Single(definition => definition.Name == "Cave Goblin")
            .Should()
            .BeEquivalentTo(
                new
                {
                    BaseHealth = 22,
                    BaseAttack = 12,
                    BaseDefense = 6,
                    BaseSpeed = 9,
                }
            );
        context
            .MonsterDefinitions.Where(definition => definition.Class == MonsterClass.Boss)
            .Should()
            .OnlyContain(definition => definition.BaseHealth >= 100);
    }

    [Fact]
    public async Task SeedAsync_EmptyTable_GivesEachDefinitionItsCriticalChance()
    {
        await using CombatDbContext context = CreateInMemoryDbContext();

        await DataSeeder.SeedAsync(context, TestContext.Current.CancellationToken);

        context
            .MonsterDefinitions.ToDictionary(
                definition => definition.Name,
                definition => definition.CriticalChance
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, int>
                {
                    ["Cave Goblin"] = 10,
                    ["Moss Wolf"] = 15,
                    ["Skeleton Scout"] = 5,
                    ["Ash Ogre"] = 5,
                    ["Crypt Warden"] = 5,
                    ["Thorn Matriarch"] = 10,
                    ["Magma Behemoth"] = 5,
                    ["Crypt Sovereign"] = 15,
                    ["Abyssal Tyrant"] = 10,
                }
            );
    }

    private static CombatDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<CombatDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CombatDbContext(options);
    }
}
