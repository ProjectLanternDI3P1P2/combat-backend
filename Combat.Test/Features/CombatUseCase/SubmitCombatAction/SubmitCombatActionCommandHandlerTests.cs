using Combat.Application.Exceptions;
using Combat.Application.Features.CombatUseCase.SubmitCombatAction;
using Combat.Application.Ports;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Exceptions;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using FluentAssertions;
using Moq;
using Serilog;

namespace Combat.Test.Features.CombatUseCase.SubmitCombatAction;

public sealed class SubmitCombatActionCommandHandlerTests
{
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly Mock<ICombatInstanceRepository> _repository = new();
    private readonly Mock<ICombatInventoryClient> _inventory = new();
    private readonly SubmitCombatActionCommandHandler _handler;
    private readonly CombatInstance _combat;
    private readonly Fighter _hero;
    private readonly Guid _owner = Guid.NewGuid();
    private readonly SubmitCombatActionCommand _command;

    public SubmitCombatActionCommandHandlerTests()
    {
        var now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
        var clock = Mock.Of<IClock>(clock => clock.UtcNow == now);
        var dice = new Mock<IDice>();
        dice.Setup(d => d.Between(It.IsAny<int>(), It.IsAny<int>()))
            .Returns((int min, int max) => min + (max - min) / 2);
        var potion = new FighterItem(
            Guid.NewGuid(),
            "Mana potion",
            "POTION",
            2,
            [new ItemEffect(ItemEffectKind.RestoreMana, false, 10, 0)]
        );
        _hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Hero",
            1,
            new FighterInitialState(100, 100, 10, 30, new FighterStats(20, 10, 20), [], [potion]),
            isFromMockedData: false,
            FighterVisual.Hero("warrior", 1, "bob1", 1)
        );
        _hero.AssignOwner(_owner);
        var monster = Fighter.CreateMonster(
            Guid.NewGuid(),
            "Goblin",
            1,
            new FighterInitialState(100, 100, 0, 0, new FighterStats(10, 10, 1), [], []),
            FighterVisual.Monster("cave-goblin", isBoss: false)
        );
        _combat = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Enemy,
            [_hero, monster],
            now,
            new CombatContext(Guid.NewGuid(), 1, 3)
        );
        _combat.Start(dice.Object, now, 30);
        _command = new SubmitCombatActionCommand(
            _combat.CombatId,
            Guid.NewGuid(),
            _hero.FighterId,
            _owner,
            FightActionType.Item,
            _hero.FighterId,
            null,
            potion.ItemId
        );
        _repository
            .Setup(repo => repo.GetByIdAsync(_combat.CombatId, _token))
            .ReturnsAsync(_combat);
        _handler = new SubmitCombatActionCommandHandler(
            _repository.Object,
            dice.Object,
            clock,
            Mock.Of<ILogger>(),
            _inventory.Object
        );
    }

    [Fact]
    public async Task Handle_ReplayedPotionConsumesAndPersistsOnce()
    {
        _inventory
            .Setup(client =>
                client.ConsumeAsync(
                    _hero.ExternalId,
                    _combat.RunId,
                    _command.ItemId!.Value,
                    _command.CommandId,
                    _combat.CombatId,
                    _owner,
                    _token
                )
            )
            .ReturnsAsync(new InventoryDebit(0, _combat.StartedAt));

        var first = await _handler.Handle(_command, _token);
        var replay = await _handler.Handle(_command, _token);

        replay.Events.Should().Equal(first.Events);
        _hero.CurrentMana.Should().Be(20);
        var recorded = _combat.History!.Actions[0];
        recorded.DebitAppliedAt.Should().Be(_combat.StartedAt);
        recorded.ConfirmedAt.Should().Be(_combat.StartedAt);
        _hero.Items.Single().Quantity.Should().Be(0);
        _inventory.Verify(
            client =>
                client.ConsumeAsync(
                    _hero.ExternalId,
                    _combat.RunId,
                    _command.ItemId!.Value,
                    _command.CommandId,
                    _combat.CombatId,
                    _owner,
                    _token
                ),
            Times.Once
        );
        _repository.Verify(repo => repo.UpdateAsync(_combat, _token), Times.Once);
    }

    [Fact]
    public async Task Handle_InvalidTargetDoesNotCallRewardsOrSaveCombat()
    {
        var act = () => _handler.Handle(_command with { TargetId = Guid.NewGuid() }, _token);

        await act.Should().ThrowAsync<FightRuleViolationException>().WithMessage("*yourself*");
        _inventory.VerifyNoOtherCalls();
        _repository.Verify(repo => repo.UpdateAsync(_combat, _token), Times.Never);
    }

    [Fact]
    public async Task Handle_RewardRejectionLeavesPotionAndCombatUnchanged()
    {
        var rejection = new ConsumableRejectedException(
            "Potion no longer available",
            new Exception()
        );
        _inventory
            .Setup(client =>
                client.ConsumeAsync(
                    _hero.ExternalId,
                    _combat.RunId,
                    _command.ItemId!.Value,
                    _command.CommandId,
                    _combat.CombatId,
                    _owner,
                    _token
                )
            )
            .ThrowsAsync(rejection);
        var act = () => _handler.Handle(_command, _token);

        (await act.Should().ThrowAsync<ConsumableRejectedException>())
            .Which.Should()
            .BeSameAs(rejection);
        _hero.CurrentMana.Should().Be(10);
        _hero.Items.Single().Quantity.Should().Be(2);
        _combat.ProcessedCommands.Should().NotContainKey(_command.CommandId);
        _repository.Verify(repo => repo.UpdateAsync(_combat, _token), Times.Never);
    }

    [Fact]
    public async Task Handle_HeroOfAnotherPlayer_IsDeniedAndChangesNothing()
    {
        var act = () => _handler.Handle(_command with { CallerPlayerId = Guid.NewGuid() }, _token);

        await act.Should().ThrowAsync<CombatAccessDeniedException>();
        _inventory.VerifyNoOtherCalls();
        _hero.Items.Single().Quantity.Should().Be(2);
        _repository.Verify(repo => repo.UpdateAsync(_combat, _token), Times.Never);
    }

    [Fact]
    public async Task Handle_ActorThatIsAMonster_IsDenied()
    {
        Guid monsterId = _combat.Fighters.Single(fighter => !fighter.IsHero).FighterId;

        var act = () => _handler.Handle(_command with { ActorId = monsterId }, _token);

        await act.Should().ThrowAsync<CombatAccessDeniedException>();
        _repository.Verify(repo => repo.UpdateAsync(_combat, _token), Times.Never);
    }

    [Fact]
    public async Task Handle_UnknownActor_IsDeniedLikeAForeignOne()
    {
        var act = () => _handler.Handle(_command with { ActorId = Guid.NewGuid() }, _token);

        await act.Should().ThrowAsync<CombatAccessDeniedException>();
    }

    [Fact]
    public async Task Handle_ReplayFromAnotherPlayer_IsDeniedToo()
    {
        _inventory
            .Setup(client =>
                client.ConsumeAsync(
                    _hero.ExternalId,
                    _combat.RunId,
                    _command.ItemId!.Value,
                    _command.CommandId,
                    _combat.CombatId,
                    _owner,
                    _token
                )
            )
            .ReturnsAsync(new InventoryDebit(1, null));
        await _handler.Handle(_command, _token);

        var act = () => _handler.Handle(_command with { CallerPlayerId = Guid.NewGuid() }, _token);

        await act.Should().ThrowAsync<CombatAccessDeniedException>();
    }
}
