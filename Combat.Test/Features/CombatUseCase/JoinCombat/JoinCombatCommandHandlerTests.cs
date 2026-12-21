using Combat.Application.Exceptions;
using Combat.Application.Features.CombatUseCase;
using Combat.Application.Features.CombatUseCase.JoinCombat;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using FluentAssertions;
using Moq;
using Serilog;

namespace Combat.Test.Features.CombatUseCase.JoinCombat;

public sealed class JoinCombatCommandHandlerTests
{
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly Mock<ICombatInstanceRepository> _repository = new();
    private readonly Guid _firstOwner = Guid.NewGuid();
    private readonly Guid _secondOwner = Guid.NewGuid();
    private readonly Guid _spectator = Guid.NewGuid();
    private readonly CombatInstance _combat;
    private readonly JoinCombatCommandHandler _handler;

    public JoinCombatCommandHandlerTests()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var dice = new Mock<IDice>();
        dice.Setup(d => d.Between(It.IsAny<int>(), It.IsAny<int>()))
            .Returns((int min, int max) => min + (max - min) / 2);
        Fighter first = Hero(_firstOwner);
        Fighter second = Hero(_secondOwner);
        var monster = Fighter.CreateMonster(
            Guid.NewGuid(),
            "Goblin",
            1,
            new FighterInitialState(100, 100, 0, 0, new FighterStats(10, 10, 1), [], [])
        );
        _combat = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Enemy,
            [first, second, monster],
            now,
            new CombatContext(Guid.NewGuid(), 1, 3, [_spectator])
        );
        _combat.Start(dice.Object, now, 30);
        _repository
            .Setup(repository => repository.GetByIdAsync(_combat.CombatId, _token))
            .ReturnsAsync(_combat);
        _handler = new JoinCombatCommandHandler(
            _repository.Object,
            dice.Object,
            Mock.Of<IClock>(clock => clock.UtcNow == now),
            Mock.Of<ILogger>()
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_OwnerOfAHero_JoinsWhicheverHeroItIs(bool first)
    {
        CombatView view = await _handler.Handle(
            new JoinCombatCommand(_combat.CombatId, first ? _firstOwner : _secondOwner),
            _token
        );

        view.CombatId.Should().Be(_combat.CombatId);
    }

    [Fact]
    public async Task Handle_PlayerWhoseHeroIsKnockedOutInTheRun_Watches()
    {
        CombatView view = await _handler.Handle(
            new JoinCombatCommand(_combat.CombatId, _spectator),
            _token
        );

        view.CombatId.Should().Be(_combat.CombatId);
        _combat
            .Fighters.Should()
            .OnlyContain(fighter => !_combat.IsHeroOwnedBy(fighter.FighterId, _spectator));
    }

    [Fact]
    public async Task Handle_PlayerWithoutAHeroInTheCombat_IsDenied()
    {
        var act = () =>
            _handler.Handle(new JoinCombatCommand(_combat.CombatId, Guid.NewGuid()), _token);

        await act.Should().ThrowAsync<CombatAccessDeniedException>();
    }

    [Fact]
    public async Task Handle_EmptyPlayerId_IsDeniedEvenWhenAHeroHasNoOwner()
    {
        var legacy = Hero(null);
        var combat = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Enemy,
            [
                legacy,
                Fighter.CreateMonster(
                    Guid.NewGuid(),
                    "Goblin",
                    1,
                    new FighterInitialState(100, 100, 0, 0, new FighterStats(10, 10, 1), [], [])
                ),
            ],
            DateTimeOffset.UtcNow,
            new CombatContext(Guid.NewGuid(), 1, 3)
        );
        _repository
            .Setup(repository => repository.GetByIdAsync(combat.CombatId, _token))
            .ReturnsAsync(combat);

        var act = () => _handler.Handle(new JoinCombatCommand(combat.CombatId, Guid.Empty), _token);

        await act.Should().ThrowAsync<CombatAccessDeniedException>();
    }

    [Fact]
    public async Task Handle_UnknownCombat_IsNotFound()
    {
        var act = () => _handler.Handle(new JoinCombatCommand(Guid.NewGuid(), _firstOwner), _token);

        await act.Should().ThrowAsync<CombatNotFoundException>();
    }

    private static Fighter Hero(Guid? owner)
    {
        Fighter hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Hero",
            1,
            new FighterInitialState(100, 100, 10, 30, new FighterStats(20, 10, 20), [], []),
            isFromMockedData: false
        );
        if (owner is { } playerId)
        {
            hero.AssignOwner(playerId);
        }

        return hero;
    }
}
