using Combat.Application.Exceptions;
using Combat.Application.Features.CombatUseCase.ReportCombatResult;
using Combat.Application.Ports;
using Combat.Application.Services;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using FluentAssertions;
using MediatR;
using Moq;
using Serilog;

namespace Combat.Test.Services;

/// <summary>End-of-combat saga: loot in Rewards, result in Dungeon, then confirm or compensate.</summary>
public sealed class CombatResultReporterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<ICombatInstanceRepository> _repository = new();
    private readonly Mock<IDungeonCombatResultClient> _dungeon = new();
    private readonly Mock<ICombatLootClient> _loot = new();
    private readonly Mock<ISender> _sender = new();
    private readonly List<string> _calls = [];

    [Fact]
    public async Task WonCombat_ReservesTheLootReportsThenConfirms()
    {
        CombatInstance combat = Win(monsters: 2);
        Setup(combat);

        bool done = await CreateReporter().ReportAsync(combat.CombatId, Token);

        done.Should().BeTrue();
        combat.LootStatus.Should().Be(CombatLootStatus.Confirmed);
        combat.ResultReportedAt.Should().Be(Now);
        _calls.Should().Equal("reserve", "reserve", "report", "confirm");
        _loot.Verify(
            loot =>
                loot.ConfirmAsync(
                    combat.RunId,
                    It.Is<IReadOnlyList<Guid>>(ids =>
                        ids.SequenceEqual(MonsterIds(combat))
                    ),
                    It.IsAny<CancellationToken>()
                ),
            Times.Once
        );
    }

    [Fact]
    public async Task WonCombat_ReservesEveryMonsterForEveryHero()
    {
        CombatInstance combat = Win(monsters: 2);
        Setup(combat);
        var requests = new List<LootReservationRequest>();
        _loot
            .Setup(loot =>
                loot.ReserveAsync(It.IsAny<LootReservationRequest>(), It.IsAny<CancellationToken>())
            )
            .Callback<LootReservationRequest, CancellationToken>((request, _) => requests.Add(request))
            .ReturnsAsync((LootReservationRequest request, CancellationToken _) =>
                new LootReservation(request.EnemyId, [], [])
            );

        await CreateReporter().ReportAsync(combat.CombatId, Token);

        requests.Select(request => request.EnemyId).Should().Equal(MonsterIds(combat));
        requests.Should().OnlyContain(request =>
            request.RunId == combat.RunId && request.EnemyKind == LootEnemyKind.Monster
        );
        requests[0]
            .Participants.Should()
            .ContainSingle()
            .Which.HeroId.Should()
            .Be(combat.Fighters.Single(fighter => fighter.IsHero).ExternalId);
    }

    [Fact]
    public async Task BossCombat_ReservesTheBossLootOnce()
    {
        CombatInstance combat = Win(monsters: 2, EncounterType.Boss);
        Setup(combat);
        var requests = new List<LootReservationRequest>();
        _loot
            .Setup(loot =>
                loot.ReserveAsync(It.IsAny<LootReservationRequest>(), It.IsAny<CancellationToken>())
            )
            .Callback<LootReservationRequest, CancellationToken>((request, _) => requests.Add(request))
            .ReturnsAsync(new LootReservation(Guid.Empty, [], []));

        await CreateReporter().ReportAsync(combat.CombatId, Token);

        LootReservationRequest boss = requests.Should().ContainSingle().Subject;
        boss.EnemyId.Should().Be(combat.CombatId);
        boss.EnemyKind.Should().Be(LootEnemyKind.Boss);
    }

    [Fact]
    public async Task DungeonRefusesTheResult_ReleasesTheReservedLoot()
    {
        CombatInstance combat = Win(monsters: 1);
        Setup(combat);
        _dungeon
            .Setup(dungeon =>
                dungeon.ReportAsync(It.IsAny<CombatResultReport>(), It.IsAny<CancellationToken>())
            )
            .Callback(() => _calls.Add("report"))
            .ThrowsAsync(new CombatResultRejectedException(combat.CombatId, "run closed"));

        bool done = await CreateReporter().ReportAsync(combat.CombatId, Token);

        done.Should().BeTrue();
        combat.LootStatus.Should().Be(CombatLootStatus.Released);
        combat.ResultReportedAt.Should().Be(Now);
        _calls.Should().Equal("reserve", "report", "release");
    }

    [Fact]
    public async Task RewardsDown_NothingIsReportedAndTheSagaIsRetried()
    {
        CombatInstance combat = Win(monsters: 1);
        Setup(combat);
        _loot
            .Setup(loot =>
                loot.ReserveAsync(It.IsAny<LootReservationRequest>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(new ExternalServiceUnavailableException("Rewards"));

        bool done = await CreateReporter().ReportAsync(combat.CombatId, Token);

        done.Should().BeFalse();
        combat.LootStatus.Should().Be(CombatLootStatus.ReservePending);
        _dungeon.Verify(
            dungeon =>
                dungeon.ReportAsync(It.IsAny<CombatResultReport>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task RewardsRefusesTheLoot_CompensatesThenReportsWithoutLoot()
    {
        CombatInstance combat = Win(monsters: 2);
        Setup(combat);
        int reservations = 0;
        _loot
            .Setup(loot =>
                loot.ReserveAsync(It.IsAny<LootReservationRequest>(), It.IsAny<CancellationToken>())
            )
            .Callback(() => _calls.Add("reserve"))
            .ReturnsAsync(() =>
                ++reservations == 1
                    ? new LootReservation(Guid.Empty, [], [])
                    : throw new CombatLootRejectedException("unknown loot table")
            );

        bool done = await CreateReporter().ReportAsync(combat.CombatId, Token);

        done.Should().BeTrue();
        combat.LootStatus.Should().Be(CombatLootStatus.Abandoned);
        combat.ResultReportedAt.Should().Be(Now);
        // The first monster was reserved before the refusal: it is released.
        _calls.Should().Equal("reserve", "reserve", "release", "report");
    }

    [Fact]
    public async Task DungeonDown_KeepsTheReservationAndResumesFromTheReport()
    {
        CombatInstance combat = Win(monsters: 1);
        Setup(combat);
        _dungeon
            .SetupSequence(dungeon =>
                dungeon.ReportAsync(It.IsAny<CombatResultReport>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(new ExternalServiceUnavailableException("Dungeon"))
            .ReturnsAsync("active");
        CombatResultReporter reporter = CreateReporter();

        bool first = await reporter.ReportAsync(combat.CombatId, Token);
        combat.LootStatus.Should().Be(CombatLootStatus.Reserved);
        bool second = await reporter.ReportAsync(combat.CombatId, Token);

        first.Should().BeFalse();
        second.Should().BeTrue();
        combat.LootStatus.Should().Be(CombatLootStatus.Confirmed);
        _loot.Verify(
            loot =>
                loot.ReserveAsync(It.IsAny<LootReservationRequest>(), It.IsAny<CancellationToken>()),
            Times.Once
        );
    }

    [Fact]
    public async Task ConfirmationFails_IsRetriedAlone()
    {
        CombatInstance combat = Win(monsters: 1);
        Setup(combat);
        _loot
            .SetupSequence(loot =>
                loot.ConfirmAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<IReadOnlyList<Guid>>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ThrowsAsync(new ExternalServiceUnavailableException("Rewards"))
            .Returns(Task.CompletedTask);
        CombatResultReporter reporter = CreateReporter();

        (await reporter.ReportAsync(combat.CombatId, Token)).Should().BeFalse();
        combat.LootStatus.Should().Be(CombatLootStatus.ConfirmPending);
        (await reporter.ReportAsync(combat.CombatId, Token)).Should().BeTrue();

        combat.LootStatus.Should().Be(CombatLootStatus.Confirmed);
        _dungeon.Verify(
            dungeon =>
                dungeon.ReportAsync(It.IsAny<CombatResultReport>(), It.IsAny<CancellationToken>()),
            Times.Once
        );
    }

    [Fact]
    public async Task SettledCombat_IsNotReplayed()
    {
        CombatInstance combat = Win(monsters: 1);
        Setup(combat);
        CombatResultReporter reporter = CreateReporter();
        await reporter.ReportAsync(combat.CombatId, Token);
        _calls.Clear();

        bool done = await reporter.ReportAsync(combat.CombatId, Token);

        done.Should().BeTrue();
        _calls.Should().BeEmpty();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private CombatResultReporter CreateReporter() =>
        new(
            _repository.Object,
            _dungeon.Object,
            _loot.Object,
            _sender.Object,
            new LoggerConfiguration().CreateLogger()
        );

    // Every collaborator succeeds; commands apply their domain transition to the combat.
    private void Setup(CombatInstance combat)
    {
        _repository
            .Setup(repository => repository.GetByIdAsync(combat.CombatId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(combat);
        _loot
            .Setup(loot =>
                loot.ReserveAsync(It.IsAny<LootReservationRequest>(), It.IsAny<CancellationToken>())
            )
            .Callback(() => _calls.Add("reserve"))
            .ReturnsAsync((LootReservationRequest request, CancellationToken _) =>
                new LootReservation(request.EnemyId, [], [])
            );
        _loot
            .Setup(loot =>
                loot.ConfirmAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<IReadOnlyList<Guid>>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback(() => _calls.Add("confirm"))
            .Returns(Task.CompletedTask);
        _loot
            .Setup(loot =>
                loot.ReleaseAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<IReadOnlyList<Guid>>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback(() => _calls.Add("release"))
            .Returns(Task.CompletedTask);
        _dungeon
            .Setup(dungeon =>
                dungeon.ReportAsync(It.IsAny<CombatResultReport>(), It.IsAny<CancellationToken>())
            )
            .Callback(() => _calls.Add("report"))
            .ReturnsAsync("active");
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<MarkCombatResultReportedCommand>(), It.IsAny<CancellationToken>())
            )
            .Callback(() => combat.MarkResultReported(Now))
            .Returns(Task.CompletedTask);
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<MarkCombatResultRejectedCommand>(), It.IsAny<CancellationToken>())
            )
            .Callback(() => combat.MarkResultRejected(Now))
            .Returns(Task.CompletedTask);
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<RecordCombatLootStepCommand>(), It.IsAny<CancellationToken>())
            )
            .Callback<RecordCombatLootStepCommand, CancellationToken>(
                (command, _) =>
                {
                    switch (command.Step)
                    {
                        case CombatLootStep.Reserved:
                            combat.MarkLootReserved();
                            break;
                        case CombatLootStep.Abandoned:
                            combat.AbandonLoot();
                            break;
                        default:
                            combat.MarkLootSettled();
                            break;
                    }
                }
            )
            .Returns(Task.CompletedTask);
    }

    private static List<Guid> MonsterIds(CombatInstance combat) =>
        [
            .. combat
                .Fighters.Where(fighter => fighter.Type == FighterType.Monster)
                .Select(fighter => fighter.FighterId),
        ];

    private static CombatInstance Win(int monsters, EncounterType encounter = EncounterType.Enemy)
    {
        Fighter hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Hero",
            1,
            new FighterInitialState(100, 100, 50, 50, new FighterStats(500, 10, 50), [], []),
            isFromMockedData: false
        );
        List<Fighter> foes =
        [
            .. Enumerable
                .Range(0, monsters)
                .Select(_ =>
                    Fighter.CreateMonster(
                        Guid.NewGuid(),
                        "Goblin",
                        1,
                        new FighterInitialState(1, 1, 0, 0, new FighterStats(1, 0, 1), [], [])
                    )
                ),
        ];
        CombatInstance combat = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            encounter,
            [hero, .. foes],
            Now,
            new CombatContext(Guid.NewGuid(), 1, 3)
        );
        var dice = new FixedDice();
        combat.Start(dice, Now, 30);
        while (!combat.IsOver)
        {
            Fighter target = foes.First(foe => !foe.IsKnockedOut);
            combat.Submit(
                new FightAction(Guid.NewGuid(), hero.FighterId, FightActionType.Attack, target.FighterId, null),
                dice,
                Now
            );
        }

        combat.Result.Should().Be(CombatResult.Victory);
        return combat;
    }

    // Middle of every range: no miss, no critical, no variance.
    private sealed class FixedDice : IDice
    {
        public int Between(int minInclusive, int maxInclusive) =>
            maxInclusive - minInclusive == 99 ? 50
            : minInclusive == 85 ? 100
            : minInclusive;
    }
}
