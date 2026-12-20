using Combat.Application.Exceptions;
using Combat.Application.Features.CombatUseCase;
using Combat.Application.Features.CombatUseCase.PassExpiredTurns;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using FluentAssertions;
using Moq;
using Serilog;

namespace Combat.Test.Features.CombatUseCase.PassExpiredTurns;

public sealed class PassExpiredTurnsCommandHandlerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly Mock<ICombatInstanceRepository> _repository = new();
    private readonly Mock<IClock> _clock = new();

    // The middle of the range: no variance, first target, no miss, no critical.
    private readonly IDice _dice = new MiddleDice();
    private readonly CombatInstance _combat;
    private readonly Fighter _hero;

    public PassExpiredTurnsCommandHandlerTests()
    {
        _hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Hero",
            1,
            new FighterInitialState(100, 100, 10, 30, new FighterStats(20, 10, 20), [], []),
            isFromMockedData: false
        );
        var monster = Fighter.CreateMonster(
            Guid.NewGuid(),
            "Goblin",
            1,
            new FighterInitialState(
                5000,
                5000,
                0,
                0,
                new FighterStats(1, 10, 1),
                [new FighterAbility("basic-attack", "Basic attack", 0, "SingleEnemy", 100)],
                []
            )
        );
        _combat = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Enemy,
            [_hero, monster],
            Start,
            new CombatContext(Guid.NewGuid(), 1, 3)
        );
        _combat.Start(_dice, Start, 60);
        _repository
            .Setup(repository => repository.GetByIdAsync(_combat.CombatId, _token))
            .ReturnsAsync(_combat);
    }

    [Fact]
    public async Task Handle_OverdueTurn_IsPassedSavedAndReturned()
    {
        _clock.SetupGet(clock => clock.UtcNow).Returns(Start.AddSeconds(61));

        CombatView? view = await Handler()
            .Handle(new PassExpiredTurnsCommand(_combat.CombatId), _token);

        view.Should().NotBeNull();
        view!.Events.Should().Contain(fightEvent => fightEvent.Type == FightEventType.TurnTimedOut);
        view.TurnDurationSeconds.Should().Be(30, "the hero let a turn pass");
        _hero.ConsecutiveTimeouts.Should().Be(1);
        _repository.Verify(repository => repository.UpdateAsync(_combat, _token), Times.Once);
    }

    [Fact]
    public async Task Handle_NothingOverdue_ChangesNothingAndSavesNothing()
    {
        _clock.SetupGet(clock => clock.UtcNow).Returns(Start.AddSeconds(59));

        CombatView? view = await Handler()
            .Handle(new PassExpiredTurnsCommand(_combat.CombatId), _token);

        view.Should().BeNull();
        _hero.ConsecutiveTimeouts.Should().Be(0);
        _repository.Verify(
            repository =>
                repository.UpdateAsync(It.IsAny<CombatInstance>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task Handle_TheSameMomentTwice_PassesTheTurnOnlyOnce()
    {
        _clock.SetupGet(clock => clock.UtcNow).Returns(Start.AddSeconds(61));
        PassExpiredTurnsCommandHandler handler = Handler();

        CombatView? first = await handler.Handle(
            new PassExpiredTurnsCommand(_combat.CombatId),
            _token
        );
        CombatView? second = await handler.Handle(
            new PassExpiredTurnsCommand(_combat.CombatId),
            _token
        );

        first.Should().NotBeNull();
        second.Should().BeNull();
        _hero.ConsecutiveTimeouts.Should().Be(1);
    }

    [Fact]
    public async Task Handle_AnAbsentHeroKeepsLosingTurnsUntilTheFightIsLost()
    {
        // The monster hits 1 per turn: the hero, never acting, goes down turn after turn.
        _clock.SetupGet(clock => clock.UtcNow).Returns(Start.AddHours(1));

        CombatView? view = await Handler()
            .Handle(new PassExpiredTurnsCommand(_combat.CombatId), _token);

        view.Should().NotBeNull();
        view!
            .Events.Count(fightEvent => fightEvent.Type == FightEventType.TurnTimedOut)
            .Should()
            .BeGreaterThan(1);
    }

    [Fact]
    public async Task Handle_UnknownCombat_IsNotFound()
    {
        var act = () => Handler().Handle(new PassExpiredTurnsCommand(Guid.NewGuid()), _token);

        await act.Should().ThrowAsync<CombatNotFoundException>();
    }

    private sealed class MiddleDice : IDice
    {
        public int Between(int minInclusive, int maxInclusive) =>
            minInclusive + ((maxInclusive - minInclusive) / 2);
    }

    private PassExpiredTurnsCommandHandler Handler() =>
        new(_repository.Object, _dice, _clock.Object, Mock.Of<ILogger>());
}
