using Combat.Application.Exceptions;
using Combat.Application.Ports;
using Combat.Domain.Enums;
using Combat.Infrastructure.Grpc.Clients;
using Combat.Infrastructure.Grpc.Configuration;
using Dungeon.Contracts.V1;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Moq;
using HeroFinalState = Combat.Application.Ports.HeroFinalState;

namespace Combat.Test.Grpc.Clients;

public sealed class DungeonCombatResultGrpcClientTests
{
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly Mock<DungeonCombatService.DungeonCombatServiceClient> _rpc = new();
    private readonly DungeonCombatResultGrpcClient _client;
    private ReportCombatResultRequest? _sent;

    public DungeonCombatResultGrpcClientTests()
    {
        _client = new DungeonCombatResultGrpcClient(
            _rpc.Object,
            Options.Create(new DungeonGrpcClientOptions())
        );
    }

    [Theory]
    [InlineData(CombatResult.Victory, CombatOutcome.Won)]
    [InlineData(CombatResult.Defeat, CombatOutcome.Lost)]
    [InlineData(CombatResult.Fled, CombatOutcome.Fled)]
    [InlineData((CombatResult)99, CombatOutcome.Unspecified)]
    public async Task Report_SendsTheWholeResultAndReturnsTheRunStatus(
        CombatResult result,
        CombatOutcome expected
    )
    {
        SetupReply(Task.FromResult(new ReportCombatResultResponse { RunStatus = "active" }));
        var original = Report(result);
        var definition = Guid.NewGuid();
        CombatResultReport report = original with
        {
            StartedAt = DateTimeOffset.UnixEpoch,
            IsSimulated = true,
            DefeatedDefinitions = new Dictionary<Guid, Guid>
            {
                { original.DefeatedElementIds[0], definition },
            },
        };

        string status = await _client.ReportAsync(report, _token);

        status.Should().Be("active");
        _sent!.CommandId.Should().Be(report.CommandId.ToString());
        _sent.CombatId.Should().Be(report.CombatId.ToString());
        _sent.RunId.Should().Be(report.RunId.ToString());
        _sent.EncounterId.Should().Be(report.EncounterId.ToString());
        _sent.Outcome.Should().Be(expected);
        _sent.EndedAt.ToDateTimeOffset().Should().Be(report.EndedAt);
        _sent.StartedAt.ToDateTimeOffset().Should().Be(report.StartedAt);
        _sent.IsSimulated.Should().BeTrue();
        _sent.DefeatedElementIds.Should().Equal(report.DefeatedElementIds[0].ToString());
        Assert.Equal(
            definition.ToString(),
            _sent.DefeatedDefinitions[original.DefeatedElementIds[0].ToString()]
        );
        var hero = _sent.Heroes.Should().ContainSingle().Subject;
        hero.HeroId.Should().Be(report.Heroes[0].HeroId.ToString());
        hero.CurrentHp.Should().Be(42);
        hero.CurrentMana.Should().Be(7);
        hero.KnockedOut.Should().BeTrue();
    }

    [Theory]
    [InlineData(StatusCode.Unavailable, typeof(ExternalServiceUnavailableException))]
    [InlineData(StatusCode.DeadlineExceeded, typeof(ExternalServiceUnavailableException))]
    [InlineData(StatusCode.Internal, typeof(ExternalServiceUnavailableException))]
    [InlineData(StatusCode.Unknown, typeof(ExternalServiceUnavailableException))]
    [InlineData(StatusCode.InvalidArgument, typeof(RpcException))]
    public async Task Report_ClassifiesDungeonFailures(StatusCode code, Type expectedType)
    {
        SetupReply(
            Task.FromException<ReportCombatResultResponse>(
                new RpcException(new Status(code, "Dungeon response"))
            )
        );

        Exception? exception = await Record.ExceptionAsync(() =>
            _client.ReportAsync(Report(CombatResult.Victory), _token)
        );

        exception.Should().BeOfType(expectedType);
    }

    private void SetupReply(Task<ReportCombatResultResponse> response) =>
        _rpc.Setup(rpc =>
                rpc.ReportCombatResultAsync(
                    It.IsAny<ReportCombatResultRequest>(),
                    It.IsAny<CallOptions>()
                )
            )
            .Callback((ReportCombatResultRequest request, CallOptions _) => _sent = request)
            .Returns(
                new AsyncUnaryCall<ReportCombatResultResponse>(
                    response,
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => new Metadata(),
                    () => { }
                )
            );

    private static CombatResultReport Report(CombatResult result) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            result,
            DateTimeOffset.UtcNow,
            [new HeroFinalState(Guid.NewGuid(), 42, 7, true)],
            [Guid.NewGuid()]
        );
}
