using Combat.Application.Features.CombatUseCase;
using Combat.Application.Features.CombatUseCase.JoinCombat;
using Combat.Application.Ports;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using Combat.Presentation.Hubs;
using Combat.Test.Integration;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Combat.Test.Presentation.Hubs;

/// <summary>
/// Real SignalR clients in the same room. Only the use case is replaced, so no database is needed.
/// </summary>
public sealed class CombatHubSynchronizationTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly CombatView _view = EquippedHeroCombat();
    private readonly CombatWebApplicationFactory _root = new("Host=unused");
    private readonly WebApplicationFactory<Program> _factory;
    private readonly List<HubConnection> _connections = [];

    public CombatHubSynchronizationTests()
    {
        var mediator = new Mock<IMediator>();
        mediator
            .Setup(m => m.Send(It.IsAny<JoinCombatCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                (JoinCombatCommand command, CancellationToken _) =>
                    _view with
                    {
                        CombatId = command.CombatId,
                    }
            );
        _factory = _root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IMediator>();
                services.AddSingleton(mediator.Object);
                services.RemoveAll<IPlayerIdentityClient>();
                services.AddSingleton(
                    Mock.Of<IPlayerIdentityClient>(identity =>
                        identity.ResolvePlayerIdAsync(
                            It.IsAny<string>(),
                            It.IsAny<CancellationToken>()
                        ) == Task.FromResult<Guid?>(Guid.NewGuid())
                    )
                );
            })
        );
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (HubConnection connection in _connections)
        {
            await connection.DisposeAsync();
        }

        await _factory.DisposeAsync();
        await _root.DisposeAsync();
    }

    [Fact]
    public async Task JoinCombat_SecondClient_GivesBothClientsTheSameInitialState()
    {
        (HubConnection first, Task<CombatSnapshotDto> pushedToFirst) = await ConnectAsync();
        (HubConnection second, _) = await ConnectAsync();
        await JoinAsync(first, _view.CombatId);

        CombatSnapshotDto returnedToSecond = await JoinAsync(second, _view.CombatId);

        CombatSnapshotDto received = await pushedToFirst.WaitAsync(Timeout, _token);
        received.Should().BeEquivalentTo(returnedToSecond);
        CombatFighterDto hero = received.Fighters.Single(fighter => fighter.Side == "hero");
        hero.Attack.Should().Be(45);
        hero.BaseStats.Should().Be(new CombatStatsDto(18, 12, 6));
        hero.Bonuses.Should()
            .Equal(
                new CombatBonusDto("Weapon", "Attack", "Flat", 23),
                new CombatBonusDto("Weapon", "Attack", "Percent", 10)
            );
    }

    [Fact]
    public async Task JoinCombat_AnotherRoom_IsNotNotified()
    {
        (HubConnection outsider, Task<CombatSnapshotDto> pushedToOutsider) = await ConnectAsync();
        (HubConnection first, Task<CombatSnapshotDto> pushedToFirst) = await ConnectAsync();
        (HubConnection second, _) = await ConnectAsync();
        await JoinAsync(outsider, Guid.NewGuid());
        await JoinAsync(first, _view.CombatId);

        await JoinAsync(second, _view.CombatId);

        // Once the room has its message, a wrong one to the outsider would have left too.
        await pushedToFirst.WaitAsync(Timeout, _token);
        await outsider.InvokeAsync<CombatCommandResult>(
            nameof(CombatHub.JoinCombat),
            new JoinCombatRequest(Guid.NewGuid()),
            _token
        );
        pushedToOutsider.IsCompleted.Should().BeFalse();
    }

    private async Task<(HubConnection, Task<CombatSnapshotDto>)> ConnectAsync()
    {
        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, CombatHub.Route), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                // The in-memory test server has no socket to upgrade.
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["X-User-Id"] = "keycloak-user";
            })
            .Build();
        _connections.Add(connection);

        var pushed = new TaskCompletionSource<CombatSnapshotDto>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        connection.On<CombatSnapshotDto>(nameof(ICombatClient.CombatStateChanged), snapshot =>
            pushed.TrySetResult(snapshot)
        );
        await connection.StartAsync(_token);
        return (connection, pushed.Task);
    }

    private async Task<CombatSnapshotDto> JoinAsync(HubConnection connection, Guid combatId)
    {
        CombatCommandResult result = await connection.InvokeAsync<CombatCommandResult>(
            nameof(CombatHub.JoinCombat),
            new JoinCombatRequest(combatId),
            _token
        );
        result.Accepted.Should().BeTrue();
        return result.Snapshot!;
    }

    private static CombatView EquippedHeroCombat()
    {
        var hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Aldric",
            3,
            new FighterInitialState(120, 120, 20, 20, new FighterStats(45, 12, 6), [], [])
            {
                BaseStats = new FighterStats(18, 12, 6),
                StatModifiers =
                [
                    new StatModifier(FighterStat.Attack, false, 23, StatModifierSource.Weapon),
                    new StatModifier(FighterStat.Attack, true, 10, StatModifierSource.Weapon),
                ],
            },
            isFromMockedData: false
        );
        var monster = Fighter.CreateMonster(
            Guid.NewGuid(),
            "Cave Goblin",
            1,
            new FighterInitialState(22, 22, 0, 0, new FighterStats(10, 5, 5), [], [])
        );
        return CombatView.From(
            CombatInstance.Create(
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                EncounterType.Enemy,
                [hero, monster],
                new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero)
            )
        );
    }
}
