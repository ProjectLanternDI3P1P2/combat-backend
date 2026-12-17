extern alias PlayerContracts;

using Combat.Application.Exceptions;
using Combat.Application.Models.HeroCombat;
using Combat.Infrastructure.Grpc.Clients;
using Combat.Infrastructure.Grpc.Configuration;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Moq;
using PlayerContracts::Player.Contracts.V1;

namespace Combat.Test.Grpc.Clients;

public sealed class PlayerHeroSnapshotGrpcClientTests
{
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly Mock<PlayerHeroService.PlayerHeroServiceClient> _rpc = new();
    private readonly PlayerHeroSnapshotGrpcClient _client;
    private readonly Guid _heroId = Guid.NewGuid();

    public PlayerHeroSnapshotGrpcClientTests() =>
        _client = new PlayerHeroSnapshotGrpcClient(
            _rpc.Object,
            Options.Create(new PlayerGrpcClientOptions())
        );

    [Fact]
    public async Task GetCombatantSnapshotAsync_WithAppearance_MapsTheReply()
    {
        SetupReply(Reply(withAppearance: true, hairColor: 3));

        HeroCombatSnapshot hero = await _client.GetCombatantSnapshotAsync(_heroId, _token);

        hero.HeroId.Should().Be(_heroId);
        hero.Name.Should().Be("Aldric");
        hero.Level.Should().Be(1, "a level below 1 is raised to 1");
        hero.Stats.Attack.Should().Be(10);
        hero.Abilities.Should().ContainSingle(ability => ability.Code == "strike");
        hero.Appearance.Should().NotBeNull();
        hero.Appearance!.HairColor.Should().Be(3);
        hero.Appearance.Gender.Should().Be("male");
    }

    [Fact]
    public async Task GetCombatantSnapshotAsync_OlderPlayer_LeavesTheGenderEmpty()
    {
        CombatantSnapshotReply reply = Reply(withAppearance: true, hairColor: 3);
        reply.Appearance.Gender = string.Empty;
        SetupReply(reply);

        HeroCombatSnapshot hero = await _client.GetCombatantSnapshotAsync(_heroId, _token);

        hero.Appearance!.Gender.Should().BeNull("the client then draws its default look");
    }

    [Fact]
    public async Task GetCombatantSnapshotAsync_BaldHero_HasNoHairColor()
    {
        SetupReply(Reply(withAppearance: true, hairColor: null));

        HeroCombatSnapshot hero = await _client.GetCombatantSnapshotAsync(_heroId, _token);

        hero.Appearance.Should().NotBeNull();
        hero.Appearance!.HairColor.Should().BeNull();
    }

    [Fact]
    public async Task GetCombatantSnapshotAsync_WithoutAppearance_LeavesItEmpty()
    {
        SetupReply(Reply(withAppearance: false, hairColor: null));

        HeroCombatSnapshot hero = await _client.GetCombatantSnapshotAsync(_heroId, _token);

        hero.Appearance.Should().BeNull();
    }

    [Fact]
    public async Task GetCombatantSnapshotAsync_NotFound_ThrowsHeroNotFound()
    {
        SetupFailure(StatusCode.NotFound);

        Func<Task> act = () => _client.GetCombatantSnapshotAsync(_heroId, _token);

        await act.Should().ThrowAsync<HeroNotFoundException>();
    }

    [Fact]
    public async Task GetCombatantSnapshotAsync_Unavailable_ThrowsExternalServiceUnavailable()
    {
        SetupFailure(StatusCode.Unavailable);

        Func<Task> act = () => _client.GetCombatantSnapshotAsync(_heroId, _token);

        await act.Should().ThrowAsync<ExternalServiceUnavailableException>();
    }

    private CombatantSnapshotReply Reply(bool withAppearance, int? hairColor)
    {
        var reply = new CombatantSnapshotReply
        {
            HeroId = _heroId.ToString(),
            Name = "Aldric",
            ClassCode = "warrior",
            Level = 0,
            CurrentHp = 50,
            MaxHp = 50,
            CurrentMana = 10,
            MaxMana = 10,
            Attack = 10,
            Defense = 5,
            Speed = 8,
        };
        reply.Abilities.Add(
            new CombatantAbility
            {
                Code = "strike",
                Name = "Strike",
                ManaCost = 5,
                TargetType = "SingleEnemy",
                Power = 150,
            }
        );
        if (withAppearance)
        {
            reply.Appearance = new HeroAppearanceReply
            {
                HeroId = _heroId.ToString(),
                SkinTone = 2,
                HairStyle = "bob1",
                Gender = "male",
            };
            if (hairColor is { } color)
            {
                reply.Appearance.HairColor = color;
            }
        }

        return reply;
    }

    private void SetupReply(CombatantSnapshotReply reply) =>
        _rpc.Setup(rpc =>
                rpc.GetCombatantSnapshotAsync(
                    It.IsAny<GetCombatantSnapshotRequest>(),
                    It.IsAny<CallOptions>()
                )
            )
            .Returns(
                new AsyncUnaryCall<CombatantSnapshotReply>(
                    Task.FromResult(reply),
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => new Metadata(),
                    () => { }
                )
            );

    private void SetupFailure(StatusCode code) =>
        _rpc.Setup(rpc =>
                rpc.GetCombatantSnapshotAsync(
                    It.IsAny<GetCombatantSnapshotRequest>(),
                    It.IsAny<CallOptions>()
                )
            )
            .Throws(new RpcException(new Status(code, "boom")));
}
