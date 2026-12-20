using Combat.Application.Features.CombatUseCase;
using Combat.Application.Features.CombatUseCase.PassExpiredTurns;
using Combat.Application.Models;
using Combat.Application.Services;
using Combat.Domain.Enums;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using Combat.Presentation.BackgroundServices;
using Combat.Presentation.Hubs;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Serilog;

namespace Combat.Test.Presentation.BackgroundServices;

public sealed class ActiveTurnTimerWorkerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly Mock<ICombatInstanceRepository> _repository = new();
    private readonly Mock<ISender> _sender = new();
    private readonly Mock<ICombatResultReporter> _reporter = new();
    private readonly Mock<ICombatClient> _group = new();
    private readonly Mock<IHubClients<ICombatClient>> _clients = new();
    private readonly ActiveTurnTimerWorker _worker;

    public ActiveTurnTimerWorkerTests()
    {
        ServiceProvider services = new ServiceCollection()
            .AddSingleton(_repository.Object)
            .AddSingleton(_sender.Object)
            .AddSingleton(_reporter.Object)
            .AddSingleton(Mock.Of<IClock>(clock => clock.UtcNow == Now))
            .BuildServiceProvider();
        var hub = new Mock<IHubContext<CombatHub, ICombatClient>>();
        hub.SetupGet(value => value.Clients).Returns(_clients.Object);
        _worker = new ActiveTurnTimerWorker(
            services.GetRequiredService<IServiceScopeFactory>(),
            hub.Object,
            Options.Create(new CombatOptions()),
            Mock.Of<ILogger>()
        );
    }

    [Fact]
    public async Task OverdueCombat_IsPassedAndItsRoomHearsTheNewState()
    {
        Guid combatId = Guid.NewGuid();
        Overdue(combatId);
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<PassExpiredTurnsCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(View(combatId, CombatStatus.Active));
        _clients
            .Setup(clients => clients.Group(CombatHub.GroupName(combatId)))
            .Returns(_group.Object);

        int moved = await _worker.PassOverdueTurnsAsync(_token);

        moved.Should().Be(1);
        _group.Verify(
            client => client.CombatStateChanged(It.IsAny<CombatSnapshotDto>()),
            Times.Once
        );
        _reporter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ACombatTheTimerEnds_IsReportedToDungeon()
    {
        Guid combatId = Guid.NewGuid();
        Overdue(combatId);
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<PassExpiredTurnsCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(View(combatId, CombatStatus.Completed));
        _clients
            .Setup(clients => clients.Group(CombatHub.GroupName(combatId)))
            .Returns(_group.Object);

        await _worker.PassOverdueTurnsAsync(_token);

        _reporter.Verify(
            reporter => reporter.ReportAsync(combatId, CancellationToken.None),
            Times.Once
        );
    }

    [Fact]
    public async Task ACombatAnotherInstanceAlreadyMoved_IsLeftAlone()
    {
        Guid combatId = Guid.NewGuid();
        Overdue(combatId);
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<PassExpiredTurnsCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync((CombatView?)null);

        int moved = await _worker.PassOverdueTurnsAsync(_token);

        moved.Should().Be(0);
        _clients.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AConcurrentUpdate_IsSkippedNotFatal()
    {
        Guid combatId = Guid.NewGuid();
        Overdue(combatId);
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<PassExpiredTurnsCommand>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(new DbUpdateConcurrencyException());

        int moved = await _worker.PassOverdueTurnsAsync(_token);

        moved.Should().Be(0);
    }

    [Fact]
    public async Task OneFailingCombat_DoesNotStopTheOthers()
    {
        Guid bad = Guid.NewGuid();
        Guid good = Guid.NewGuid();
        Overdue(bad, good);
        _sender
            .Setup(sender =>
                sender.Send(
                    It.Is<PassExpiredTurnsCommand>(c => c.CombatId == bad),
                    It.IsAny<CancellationToken>()
                )
            )
            .ThrowsAsync(new InvalidOperationException("boom"));
        _sender
            .Setup(sender =>
                sender.Send(
                    It.Is<PassExpiredTurnsCommand>(c => c.CombatId == good),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(View(good, CombatStatus.Active));
        _clients.Setup(clients => clients.Group(CombatHub.GroupName(good))).Returns(_group.Object);

        int moved = await _worker.PassOverdueTurnsAsync(_token);

        moved.Should().Be(1);
    }

    [Fact]
    public async Task NothingOverdue_DoesNothing()
    {
        Overdue();

        (await _worker.PassOverdueTurnsAsync(_token)).Should().Be(0);

        _sender.VerifyNoOtherCalls();
    }

    private void Overdue(params Guid[] ids) =>
        _repository
            .Setup(repository =>
                repository.ListOverdueAsync(Now, It.IsAny<int>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(ids);

    private static CombatView View(Guid combatId, CombatStatus status) =>
        new(
            combatId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            EncounterType.Enemy,
            status,
            status == CombatStatus.Completed ? CombatResult.Defeat : null,
            1,
            1,
            null,
            null,
            30,
            [],
            [],
            []
        );
}
