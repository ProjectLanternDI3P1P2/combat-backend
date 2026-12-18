using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using Combat.Infrastructure.Persistence;
using Combat.Infrastructure.Persistence.Records;
using Combat.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Combat.Test.Persistence.Repositories;

public sealed class CombatInstanceRepositoryTests
{
    [Fact]
    public async Task AddAsync_NewCombat_PersistsTheCombatAndItsFighters()
    {
        await using CombatDbContext context = CreateInMemoryDbContext();
        var repository = new CombatInstanceRepository(context);
        CombatInstance combat = CreateCombat();

        await repository.AddAsync(combat, TestContext.Current.CancellationToken);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        CombatInstanceRecord? stored = await context
            .CombatInstances.Include(instance => instance.Fighters)
            .SingleOrDefaultAsync(
                instance => instance.CombatId == combat.CombatId,
                TestContext.Current.CancellationToken
            );

        stored.Should().NotBeNull();
        stored!.Fighters.Should().HaveCount(2);
        stored.EncounterType.Should().Be(EncounterType.Enemy);
    }

    [Fact]
    public async Task GetByCommandIdAsync_ExistingCombat_ReturnsTheSameState()
    {
        await using CombatDbContext context = CreateInMemoryDbContext();
        var repository = new CombatInstanceRepository(context);
        CombatInstance combat = CreateCombat();
        await repository.AddAsync(combat, TestContext.Current.CancellationToken);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        CombatInstance? result = await repository.GetByCommandIdAsync(
            combat.CommandId,
            TestContext.Current.CancellationToken
        );

        result.Should().NotBeNull();
        result!.CombatId.Should().Be(combat.CombatId);
        result.SessionId.Should().Be(combat.SessionId);
        result.EncounterId.Should().Be(combat.EncounterId);
        result.EncounterType.Should().Be(EncounterType.Enemy);
        result.Status.Should().Be(CombatStatus.Active);
        result.Fighters.Should().HaveCount(2);
        Fighter hero = result.Fighters.Single(fighter => fighter.Type == FighterType.Hero);
        hero.Name.Should().Be("Aldric");
        hero.CurrentHp.Should().Be(100);
        hero.MaxHp.Should().Be(100);
        hero.CurrentMana.Should().Be(50);
        hero.MaxMana.Should().Be(50);
        hero.Stats.Attack.Should().Be(10);
        hero.Visual.Should().Be(FighterVisual.Hero("warrior", 2, "dap1", 5, "male"));
        hero.Abilities.Should().ContainSingle();
        hero.Items.Should().ContainSingle().Which.Quantity.Should().Be(2);
        hero.InitialState.ActiveWeapon.Should()
            .Be(combat.Fighters.Single(f => f.Type == FighterType.Hero).InitialState.ActiveWeapon);
    }

    [Fact]
    public async Task GetByIdAsync_EquippedHero_KeepsTheBaseStatsAndTheModifiers()
    {
        await using CombatDbContext context = CreateInMemoryDbContext();
        var repository = new CombatInstanceRepository(context);
        CombatInstance combat = CreateCombat();
        await repository.AddAsync(combat, TestContext.Current.CancellationToken);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        CombatInstance? result = await repository.GetByIdAsync(
            combat.CombatId,
            TestContext.Current.CancellationToken
        );

        Fighter hero = result!.Fighters.Single(fighter => fighter.Type == FighterType.Hero);
        hero.Stats.Should().Be(new FighterStats(10, 5, 8));
        hero.InitialState.BaseStats.Should().Be(new FighterStats(7, 4, 9));
        hero.InitialState.StatModifiers.Should()
            .Equal(
                new StatModifier(FighterStat.Attack, false, 3, StatModifierSource.Weapon),
                new StatModifier(FighterStat.Speed, true, -10.5, StatModifierSource.Equipment)
            );
    }

    [Fact]
    public async Task GetByIdAsync_MonsterWithItsOwnCriticalChance_KeepsIt()
    {
        await using CombatDbContext context = CreateInMemoryDbContext();
        var repository = new CombatInstanceRepository(context);
        CombatInstance combat = CreateCombat();
        await repository.AddAsync(combat, TestContext.Current.CancellationToken);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();

        CombatInstance? result = await repository.GetByIdAsync(
            combat.CombatId,
            TestContext.Current.CancellationToken
        );

        result!.Fighters.Single(fighter => !fighter.IsHero).CriticalChance.Should().Be(15);
        result.Fighters.Single(fighter => fighter.IsHero).CriticalChance.Should().Be(10);
    }

    [Fact]
    public async Task GetByEncounterIdAsync_ExistingCombat_ReturnsIt()
    {
        await using CombatDbContext context = CreateInMemoryDbContext();
        var repository = new CombatInstanceRepository(context);
        CombatInstance combat = CreateCombat();
        await repository.AddAsync(combat, TestContext.Current.CancellationToken);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        CombatInstance? result = await repository.GetByEncounterIdAsync(
            combat.EncounterId,
            TestContext.Current.CancellationToken
        );

        result.Should().NotBeNull();
        result!.CombatId.Should().Be(combat.CombatId);
    }

    [Fact]
    public async Task GetByCommandIdAsync_UnknownCommand_ReturnsNull()
    {
        await using CombatDbContext context = CreateInMemoryDbContext();
        var repository = new CombatInstanceRepository(context);

        CombatInstance? result = await repository.GetByCommandIdAsync(
            Guid.NewGuid(),
            TestContext.Current.CancellationToken
        );

        result.Should().BeNull();
    }

    private static CombatDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<CombatDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CombatDbContext(options);
    }

    private static CombatInstance CreateCombat()
    {
        var heroState = new FighterInitialState(
            currentHp: 100,
            maxHp: 100,
            currentMana: 50,
            maxMana: 50,
            stats: new FighterStats(10, 5, 8),
            abilities: [new FighterAbility("strike", "Strike", 5, "SingleEnemy", 150)],
            items: [new FighterItem(Guid.NewGuid(), "Health Potion", "Consumable", 2)]
        )
        {
            ActiveWeapon = new FighterWeapon(Guid.NewGuid(), null, "Sword", 20),
            BaseStats = new FighterStats(7, 4, 9),
            StatModifiers =
            [
                new StatModifier(FighterStat.Attack, false, 3, StatModifierSource.Weapon),
                new StatModifier(FighterStat.Speed, true, -10.5, StatModifierSource.Equipment),
            ],
        };
        var monsterState = new FighterInitialState(
            currentHp: 20,
            maxHp: 20,
            currentMana: 0,
            maxMana: 0,
            stats: new FighterStats(4, 2, 3),
            abilities: [new FighterAbility("basic-attack", "Basic attack", 0, "SingleEnemy", 100)],
            items: []
        )
        {
            CriticalChance = 15,
        };

        return CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Enemy,
            [
                Fighter.CreateHero(
                    Guid.NewGuid(),
                    "Aldric",
                    3,
                    heroState,
                    false,
                    FighterVisual.Hero("warrior", 2, "dap1", 5, "male")
                ),
                Fighter.CreateMonster(Guid.NewGuid(), "Cave Goblin", 1, monsterState),
            ],
            DateTimeOffset.UtcNow
        );
    }
}
