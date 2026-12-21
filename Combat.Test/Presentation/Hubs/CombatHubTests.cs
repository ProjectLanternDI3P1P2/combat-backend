using Combat.Application.Exceptions;
using Combat.Application.Features.CombatUseCase;
using Combat.Application.Features.CombatUseCase.JoinCombat;
using Combat.Application.Features.CombatUseCase.SubmitCombatAction;
using Combat.Application.Ports;
using Combat.Application.Services;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Exceptions;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using Combat.Presentation.Hubs;
using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Moq;
using Serilog.Core;

namespace Combat.Test.Presentation.Hubs;

public sealed class CombatHubTests : IDisposable
{
    private const string ConnectionId = "connection-1";

    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private static readonly Guid Caller = Guid.Parse("00000000-0000-4000-8000-0000000000c1");

    private readonly Mock<IMediator> _mediator = new();
    private readonly Mock<IPlayerIdentityClient> _identity = new();
    private readonly Mock<ICombatResultReporter> _reporter = new();
    private readonly Mock<IGroupManager> _groups = new();
    private readonly Mock<IHubCallerClients<ICombatClient>> _clients = new();
    private readonly Mock<ICombatClient> _group = new();
    private readonly Mock<ICombatClient> _others = new();
    private readonly CombatView _view = ActiveCombat();
    private readonly CombatHub _hub;

    public CombatHubTests()
    {
        var context = new Mock<HubCallerContext>();
        context.SetupGet(c => c.ConnectionId).Returns(ConnectionId);
        context.SetupGet(c => c.ConnectionAborted).Returns(_token);
        var features = new FeatureCollection();
        var http = new DefaultHttpContext();
        http.Request.Headers["X-User-Id"] = "keycloak-user";
        features.Set<IHttpContextFeature>(new FakeHttpContextFeature { HttpContext = http });
        context.SetupGet(c => c.Features).Returns(features);
        context.SetupGet(c => c.Items).Returns(new Dictionary<object, object?>());
        _identity
            .Setup(identity => identity.ResolvePlayerIdAsync("keycloak-user", _token))
            .ReturnsAsync(Caller);
        _clients
            .Setup(clients => clients.Group(CombatHub.GroupName(_view.CombatId)))
            .Returns(_group.Object);
        _clients
            .Setup(clients => clients.OthersInGroup(CombatHub.GroupName(_view.CombatId)))
            .Returns(_others.Object);

        _hub = new CombatHub(_mediator.Object, _reporter.Object, _identity.Object, Logger.None)
        {
            Context = context.Object,
            Groups = _groups.Object,
            Clients = _clients.Object,
        };
    }

    private sealed class FakeHttpContextFeature : IHttpContextFeature
    {
        public HttpContext? HttpContext { get; set; }
    }

    public static TheoryData<Exception, string> Failures =>
        new()
        {
            {
                new ValidationException([new ValidationFailure("CombatId", "Required.")]),
                CombatCommandErrorCodes.Validation
            },
            { new CombatNotFoundException(Guid.NewGuid()), CombatCommandErrorCodes.NotFound },
            { new CombatAccessDeniedException(Guid.NewGuid()), CombatCommandErrorCodes.Forbidden },
            {
                new ConsumableRejectedException("No potion left.", new InvalidOperationException()),
                CombatCommandErrorCodes.Refused
            },
            {
                new FightRuleViolationException(Guid.NewGuid(), "Not your turn."),
                CombatCommandErrorCodes.Refused
            },
            { new DbUpdateConcurrencyException(), CombatCommandErrorCodes.Conflict },
            { new InvalidOperationException("secret detail"), CombatCommandErrorCodes.Internal },
        };

    public void Dispose() => _hub.Dispose();

    [Fact]
    public async Task OnConnected_WithoutHttpContext_DoesNotFail()
    {
        Exception? exception = await Record.ExceptionAsync(_hub.OnConnectedAsync);

        exception.Should().BeNull();
    }

    [Theory]
    [InlineData("flee")]
    [InlineData("Flee")]
    [InlineData("escape")]
    public async Task SubmitAction_AnyWayToFlee_IsRefusedAndTheCombatIsLeftAlone(string type)
    {
        CombatCommandResult result = await _hub.SubmitAction(Action(type));

        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(CombatCommandErrorCodes.Validation);
        result.Snapshot.Should().BeNull();
        _mediator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task JoinCombat_AddsTheConnectionToTheGroupAndReturnsTheState()
    {
        SetupJoin(_view);

        CombatCommandResult result = await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));

        result.Accepted.Should().BeTrue();
        result.Snapshot!.Id.Should().Be(_view.CombatId);
        result.Snapshot.Status.Should().Be("active");
        result.Snapshot.Trigger.Should().Be("collision");
        result.Snapshot.Result.Should().BeNull();
        result.Snapshot.Turn!.ActorId.Should().Be(_view.ActiveFighterId!.Value);
        result.Snapshot.Fighters.Select(f => f.Side).Should().BeEquivalentTo("hero", "monster");
        _groups.Verify(
            groups =>
                groups.AddToGroupAsync(ConnectionId, CombatHub.GroupName(_view.CombatId), _token),
            Times.Once
        );
        _reporter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task JoinCombat_SendsTheSameStateToTheOthersInTheRoom()
    {
        SetupJoin(_view);

        CombatCommandResult result = await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));

        _others.Verify(others => others.CombatStateChanged(result.Snapshot!), Times.Once);
        _group.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(CombatResult.Victory, "victory")]
    [InlineData(CombatResult.Defeat, "defeat")]
    [InlineData(CombatResult.Fled, "fled")]
    public async Task JoinCombat_FinishedCombat_ReportsItAndSendsTheResult(
        CombatResult combatResult,
        string expected
    )
    {
        SetupJoin(Finished(combatResult));

        CombatCommandResult result = await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));

        result.Snapshot!.Status.Should().Be("finished");
        result.Snapshot.Result.Should().Be(expected);
        result.Snapshot.Turn.Should().BeNull();
        result
            .Snapshot.Round.Should()
            .Be(_view.Round, "the end screen tells how many rounds it took");
        _reporter.Verify(
            reporter => reporter.ReportAsync(_view.CombatId, CancellationToken.None),
            Times.Once
        );
    }

    [Fact]
    public async Task JoinCombat_ReportFails_IsStillAccepted()
    {
        SetupJoin(Finished(CombatResult.Victory));
        _reporter
            .Setup(reporter => reporter.ReportAsync(_view.CombatId, CancellationToken.None))
            .ThrowsAsync(new InvalidOperationException("Dungeon is down."));

        CombatCommandResult result = await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));

        result.Accepted.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Failures), DisableDiscoveryEnumeration = true)]
    public async Task JoinCombat_Failure_IsRefusedWithItsCodeAndJoinsNoGroup(
        Exception failure,
        string expectedCode
    )
    {
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<JoinCombatCommand>(), _token))
            .ThrowsAsync(failure);

        CombatCommandResult result = await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));

        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(expectedCode);
        result.Error.Message.Should().NotContain("secret detail");
        _groups.VerifyNoOtherCalls();
        _others.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SubmitAction_Accepted_SendsTheStateToTheGroupAndReturnsTheEvents()
    {
        SubmitActionRequest request = Action("ATTACK");
        var damaged = new FightEvent(
            1,
            1,
            FightEventType.Damaged,
            request.ActorId,
            request.TargetId,
            12,
            null,
            IsCritical: true
        );
        _mediator
            .Setup(mediator =>
                mediator.Send(
                    It.Is<SubmitCombatActionCommand>(command =>
                        command.CombatId == request.CombatId
                        && command.CommandId == request.CommandId
                        && command.ActorId == request.ActorId
                        && command.Type == FightActionType.Attack
                        && command.TargetId == request.TargetId
                    ),
                    _token
                )
            )
            .ReturnsAsync(new CombatActionResult(_view, [damaged]));

        CombatCommandResult result = await _hub.SubmitAction(request);

        result.Accepted.Should().BeTrue();
        result.CommandId.Should().Be(request.CommandId);
        result
            .Events.Should()
            .Equal(
                new CombatEventDto(
                    1,
                    1,
                    "damaged",
                    request.ActorId,
                    request.TargetId,
                    12,
                    null,
                    true
                )
            );
        _group.Verify(group => group.CombatStateChanged(result.Snapshot!), Times.Once);
    }

    [Fact]
    public async Task PassTurn_SendsAPassAction()
    {
        _mediator
            .Setup(mediator =>
                mediator.Send(
                    It.Is<SubmitCombatActionCommand>(command =>
                        command.Type == FightActionType.Pass && command.TargetId == null
                    ),
                    _token
                )
            )
            .ReturnsAsync(new CombatActionResult(_view, []));

        CombatCommandResult result = await _hub.PassTurn(
            new PassTurnRequest(Guid.NewGuid(), _view.CombatId, Guid.NewGuid())
        );

        result.Accepted.Should().BeTrue();
    }

    [Fact]
    public async Task PassTurn_WithoutCommandId_IsRefused()
    {
        CombatCommandResult result = await _hub.PassTurn(
            new PassTurnRequest(Guid.Empty, _view.CombatId, Guid.NewGuid())
        );

        result.Error!.Code.Should().Be(CombatCommandErrorCodes.Validation);
        _mediator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task JoinCombat_SendsThePlayerBehindTheConnection()
    {
        SetupJoin(_view);

        await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));

        _mediator.Verify(
            mediator => mediator.Send(new JoinCombatCommand(_view.CombatId, Caller), _token),
            Times.Once
        );
    }

    [Fact]
    public async Task JoinCombat_UnknownUser_IsForbiddenAndNeverReachesTheUseCase()
    {
        _identity
            .Setup(identity => identity.ResolvePlayerIdAsync("keycloak-user", _token))
            .ReturnsAsync((Guid?)null);

        CombatCommandResult result = await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));

        result.Error!.Code.Should().Be(CombatCommandErrorCodes.Forbidden);
        _mediator.VerifyNoOtherCalls();
        _groups.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SubmitAction_WithoutUserHeader_IsForbidden()
    {
        var anonymous = new Mock<HubCallerContext>();
        anonymous.SetupGet(c => c.ConnectionId).Returns(ConnectionId);
        anonymous.SetupGet(c => c.ConnectionAborted).Returns(_token);
        anonymous.SetupGet(c => c.Features).Returns(new FeatureCollection());
        anonymous.SetupGet(c => c.Items).Returns(new Dictionary<object, object?>());
        _hub.Context = anonymous.Object;

        CombatCommandResult result = await _hub.SubmitAction(Action("attack"));

        result.Error!.Code.Should().Be(CombatCommandErrorCodes.Forbidden);
        _identity.VerifyNoOtherCalls();
        _mediator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SubmitAction_SendsThePlayerBehindTheConnectionAsTheCaller()
    {
        SubmitActionRequest request = Action("attack");
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<SubmitCombatActionCommand>(), _token))
            .ThrowsAsync(new CombatAccessDeniedException(request.CombatId));

        CombatCommandResult result = await _hub.SubmitAction(request);

        result.Error!.Code.Should().Be(CombatCommandErrorCodes.Forbidden);
        _mediator.Verify(
            mediator =>
                mediator.Send(
                    It.Is<SubmitCombatActionCommand>(command =>
                        command.CallerPlayerId == Caller && command.ActorId == request.ActorId
                    ),
                    _token
                ),
            Times.Once
        );
        _group.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task TheCallerIsResolvedOncePerConnection()
    {
        SetupJoin(_view);

        await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));
        await _hub.JoinCombat(new JoinCombatRequest(_view.CombatId));

        _identity.Verify(
            identity => identity.ResolvePlayerIdAsync("keycloak-user", _token),
            Times.Once
        );
    }

    private SubmitActionRequest Action(string type) =>
        new(Guid.NewGuid(), _view.CombatId, Guid.NewGuid(), type, Guid.NewGuid(), null);

    private void SetupJoin(CombatView view) =>
        _mediator
            .Setup(mediator => mediator.Send(new JoinCombatCommand(_view.CombatId, Caller), _token))
            .ReturnsAsync(view);

    private CombatView Finished(CombatResult result) =>
        _view with
        {
            Status = CombatStatus.Completed,
            Result = result,
            ActiveFighterId = null,
        };

    private static CombatView ActiveCombat()
    {
        var now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
        var dice = new Mock<IDice>();
        dice.Setup(d => d.Between(It.IsAny<int>(), It.IsAny<int>()))
            .Returns((int min, int max) => min + (max - min) / 2);
        var hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Aldric",
            1,
            new FighterInitialState(
                100,
                100,
                10,
                30,
                new FighterStats(20, 10, 20),
                [new FighterAbility("slash", "Slash", 5, "SingleEnemy", 10)],
                []
            ),
            isFromMockedData: false,
            FighterVisual.Hero("warrior", 1, "bob1", 1)
        );
        var monster = Fighter.CreateMonster(
            Guid.NewGuid(),
            "Goblin",
            1,
            new FighterInitialState(100, 100, 0, 0, new FighterStats(10, 10, 1), [], []),
            FighterVisual.Monster("cave-goblin", isBoss: false)
        );
        var combat = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Enemy,
            [hero, monster],
            now,
            new CombatContext(Guid.NewGuid(), 1, 3)
        );
        combat.Start(dice.Object, now, 30);
        return CombatView.From(combat);
    }
}
