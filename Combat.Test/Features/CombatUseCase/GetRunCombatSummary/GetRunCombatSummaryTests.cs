using Combat.Application.Features.CombatUseCase.GetRunCombatSummary;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Repositories;
using Combat.Domain.ValueObjects;
using Moq;

namespace Combat.Test.Features.CombatUseCase.GetRunCombatSummary;

public sealed class GetRunCombatSummaryTests
{
    private readonly Guid runId = Guid.NewGuid();
    private readonly Guid owner = Guid.NewGuid();
    private readonly Guid spectator = Guid.NewGuid();
    private readonly Guid heroId = Guid.NewGuid();

    [Fact]
    public void Summary_CountsEffectiveHeroEffectsOnceAndKeepsWinsBeforeDefeat()
    {
        var first = Fight(CombatResult.Victory, true);
        var second = Fight(CombatResult.Defeat, false);

        var result = RunCombatSummary.From(runId, [first, second]);

        Assert.True(result.IsComplete);
        Assert.Equal(2, result.Totals.Combats);
        Assert.Equal(1, result.Totals.Victories);
        Assert.Equal(1, result.Totals.Defeats);
        Assert.Equal(6, result.Totals.Rounds);
        Assert.Equal(120, result.Totals.DamageDealt);
        Assert.Equal(24, result.Totals.DamageTaken);
        Assert.Equal(12, result.Totals.HealingDone);
        Assert.Equal(10, result.Totals.ManaRestored);
        Assert.Equal(2, result.Totals.CriticalHits);
        Assert.Equal(2, result.Totals.Attacks);
        Assert.Equal(2, result.Totals.AbilitiesUsed);
        Assert.Equal(2, result.Totals.ItemsUsed);
        Assert.Equal(1, result.Totals.EnemiesDefeated);
        Assert.Equal(1, result.Totals.BossesDefeated);
        var hero = Assert.Single(result.Heroes);
        Assert.Equal(heroId, hero.HeroId);
        Assert.Equal(120, hero.DamageDealt);
        Assert.Equal(12, hero.HealingDone);
        Assert.Equal(first.CombatId, Assert.Single(hero.WonCombatIds));
        Assert.Equal(second.EndedAt, result.LastCombatEndedAt);
    }

    [Fact]
    public void Summary_DoesNotCallAnActiveCombatComplete()
    {
        Assert.False(RunCombatSummary.From(runId, [Fight(null, false)]).IsComplete);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Query_AllowsAnOwnerAndAKnockedOutSpectator(bool isOwner)
    {
        var repository = new Mock<ICombatInstanceRepository>();
        repository
            .Setup(r => r.GetByRunIdAsync(runId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Fight(CombatResult.Victory, true)]);
        var result = await new GetRunCombatSummaryQueryHandler(repository.Object).Handle(
            new GetRunCombatSummaryQuery(runId, isOwner ? owner : spectator),
            TestContext.Current.CancellationToken
        );
        Assert.Equal(runId, result.RunId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Query_UnknownRunsAndOutsidersAreIndistinguishable(bool exists)
    {
        var repository = new Mock<ICombatInstanceRepository>();
        repository
            .Setup(r => r.GetByRunIdAsync(runId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(exists ? [Fight(CombatResult.Victory, true)] : []);
        var handler = new GetRunCombatSummaryQueryHandler(repository.Object);
        var error = await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            handler.Handle(
                new GetRunCombatSummaryQuery(runId, Guid.NewGuid()),
                TestContext.Current.CancellationToken
            )
        );
        Assert.Equal("No combat recap is available for this run.", error.Message);
    }

    private CombatInstance Fight(CombatResult? result, bool boss)
    {
        var hero = Fighter.CreateHero(
            heroId,
            "Aster",
            4,
            new FighterInitialState(50, 100, 10, 50, new FighterStats(20, 10, 10), [], []),
            false,
            FighterVisual.Hero("warrior", 1, "bob1", 1)
        );
        hero.AssignOwner(owner);
        var monster = Fighter.CreateMonster(
            Guid.NewGuid(),
            "Goblin",
            2,
            new FighterInitialState(
                result == CombatResult.Victory ? 0 : 20,
                100,
                0,
                0,
                new FighterStats(10, 10, 10),
                [],
                []
            )
            {
                MonsterClass = boss ? MonsterClass.Boss : MonsterClass.Ordinary,
            },
            FighterVisual.Monster("goblin", boss)
        );
        FightEvent[] events =
        [
            new(1, 1, FightEventType.Attacked, hero.FighterId, monster.FighterId, 0, null),
            new(2, 1, FightEventType.Damaged, hero.FighterId, monster.FighterId, 60, null, true),
            new(3, 1, FightEventType.Damaged, monster.FighterId, hero.FighterId, 12, null),
            new(4, 2, FightEventType.Healed, hero.FighterId, hero.FighterId, 6, "Potion"),
            new(5, 2, FightEventType.Healed, monster.FighterId, monster.FighterId, 900, null),
            new(6, 2, FightEventType.ManaRestored, hero.FighterId, hero.FighterId, 5, null),
            new(7, 2, FightEventType.AbilityUsed, hero.FighterId, monster.FighterId, 5, "Strike"),
            new(8, 2, FightEventType.ItemUsed, hero.FighterId, hero.FighterId, 0, "Potion"),
        ];
        var ended = new DateTimeOffset(2026, 12, 30, 12, boss ? 1 : 2, 0, TimeSpan.Zero);
        return CombatInstance.Rehydrate(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            boss ? EncounterType.Boss : EncounterType.Enemy,
            result.HasValue ? CombatStatus.Completed : CombatStatus.Active,
            ended.AddMinutes(-1),
            [hero, monster],
            CombatProgress.Empty with
            {
                Context = new CombatContext(runId, 1, 1, [spectator]),
                Result = result,
                Round = 3,
                EndedAt = result.HasValue ? ended : null,
                Events = events,
            }
        );
    }
}
