using Combat.Domain.Enums;
using Combat.Infrastructure.Messaging;
using Combat.Infrastructure.Persistence;
using Combat.Infrastructure.Persistence.Records;
using Combat.Infrastructure.Services;
using FluentAssertions;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Leaderboard.Contracts.Collection.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Progression.Combat.V1;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Reward.Contracts.Events.V1;
using Result = Combat.Domain.Enums.CombatResult;

namespace Combat.Test.Integration;

public sealed partial class CombatProofTests : IAsyncLifetime
{
    private TestDatabase database = null!;
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() =>
        database = await TestDatabase.CreateAsync($"combat_proofs_{Guid.NewGuid():N}");

    public ValueTask DisposeAsync() => database.DisposeAsync();

    private CombatDbContext Context() =>
        new(
            new DbContextOptionsBuilder<CombatDbContext>()
                .UseNpgsql(database.ConnectionString)
                .Options
        );

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Win_WaitsForBothProofsAndPublishesOneFrozenRoster(bool rewardFirst)
    {
        var (combat, accepted, reward) = await SeedAsync();
        (await StoreAsync(rewardFirst ? reward : accepted)).Should().BeTrue();
        (await ProofAsync()).Payload.Should().BeNull();
        (await StoreAsync(rewardFirst ? accepted : reward)).Should().BeTrue();
        var proof = await ProofAsync();
        // Pre-upgrade combats retain C05 without claiming any detail coverage.
        proof.EvidencePayload.Should().BeNull();
        var envelope = GameEventEnvelope.Parser.ParseFrom(proof.Payload);
        envelope.MessageId.Should().Be(proof.MessageId.ToString());
        envelope.EventType.Should().Be("combat.combat-completed");
        envelope.OccurredAt.Should().Be(accepted.CombatEndedAt);
        var completion = envelope.CombatCompleted;
        completion.EncounterId.Should().Be(accepted.EncounterId);
        completion.DungeonAcceptanceId.Should().Be(accepted.MessageId);
        completion.RewardsConfirmationId.Should().Be(reward.RewardsConfirmationId);
        completion.Result.DungeonId.Should().Be(accepted.RunId);
        completion
            .Result.Participants.Select(f => f.PlayerId)
            .Should()
            .Equal(accepted.Participants.Select(f => f.PlayerId));
        completion.Heroes.Should().HaveCount(2);
        var hero = completion.Heroes[0];
        hero.HasKnockedOut.Should().BeTrue();
        hero.Eligible.Should().BeTrue();
        hero.Reason.Should().Be("standing");
        hero.HpEnd.Should().Be(28);
        hero.HpMaxEnd.Should().Be(35);
        hero.ManaEnd.Should().Be(7);
        completion.Heroes[1].Eligible.Should().BeFalse();
        completion.Heroes[1].Reason.Should().Be("knocked_out");
        completion.Heroes[1].HasHpEnd.Should().BeTrue();
        completion.Heroes[1].HpEnd.Should().Be(0);
        completion
            .Result.MonsterResults.Select(m => m.Monster.Rank)
            .Should()
            .Equal(MonsterRank.Boss, MonsterRank.MiniBoss, MonsterRank.Normal);
        completion
            .Result.MonsterResults.Should()
            .OnlyContain(m => m.Outcome == MonsterOutcome.Defeated);
        var boss = completion.Result.MonsterResults[0].Monster;
        boss.ElementId.Should().Be(combat.Fighters[2].ExternalId.ToString());
        boss.MonsterTypeId.Should().Be(combat.Fighters[2].MonsterDefinitionId.ToString());
        boss.MonsterInstanceId.Should().Be(combat.Fighters[2].FighterId.ToString());

        (await Task.WhenAll(StoreAsync(reward), StoreAsync(accepted)))
            .Should()
            .OnlyContain(ok => ok);
        (await ProofAsync()).Payload.Should().Equal(proof.Payload);
    }

    [Fact]
    public async Task SimultaneousDeliveries_DoNotLoseAProofOrDuplicateACompletion()
    {
        var (_, accepted, reward) = await SeedAsync();
        (
            await Task.WhenAll(
                StoreAsync(reward),
                StoreAsync(accepted),
                StoreAsync(reward),
                StoreAsync(accepted)
            )
        )
            .Should()
            .OnlyContain(ok => ok);
        var proof = await ProofAsync();
        proof.Payload.Should().NotBeNull();
        proof.RewardsConfirmationId.ToString().Should().Be(reward.RewardsConfirmationId);
        proof.DungeonAcceptanceId.ToString().Should().Be(accepted.MessageId);
    }

    [Fact]
    public async Task Loss_RequiresOnlyDungeonAndRetainsSurvivingMonsters()
    {
        var (_, accepted, reward) = await SeedAsync(won: false);
        (await StoreAsync(reward)).Should().BeFalse();
        (await StoreAsync(accepted)).Should().BeTrue();
        var proof = await ProofAsync();
        var completion = GameEventEnvelope.Parser.ParseFrom(proof.Payload).CombatCompleted;
        completion.HasRewardsConfirmationId.Should().BeFalse();
        completion.Result.Outcome.Should().Be(CombatOutcome.Lost);
        completion.Heroes.Should().OnlyContain(actor => !actor.Eligible);
        completion.Result.MonsterResults[0].Outcome.Should().Be(MonsterOutcome.Survived);
    }

    [Fact]
    public async Task MismatchedAndIncompleteProofs_NeverReleaseAWin()
    {
        var (_, accepted, reward) = await SeedAsync();
        var wrongHero = accepted.Clone();
        wrongHero.Participants[0].PlayerId = Guid.NewGuid().ToString();
        (await StoreAsync(wrongHero)).Should().BeFalse();
        var unknown = accepted.Clone();
        unknown.Participants[0].ClearStateKnown();
        (await StoreAsync(unknown)).Should().BeFalse();
        var wrongTime = accepted.Clone();
        wrongTime.CombatEndedAt.Seconds++;
        (await StoreAsync(wrongTime)).Should().BeFalse();
        var invalid = reward.Clone();
        invalid.Status = CombatRewardStatus.NoBeneficiaries;
        (await StoreAsync(invalid)).Should().BeFalse();
        var stale = reward.Clone();
        stale.DungeonAcceptanceId = Guid.NewGuid().ToString();
        stale.RewardsConfirmationId = Guid.NewGuid().ToString();
        (await StoreAsync(stale)).Should().BeTrue();
        (await StoreAsync(accepted)).Should().BeTrue();
        (await StoreAsync(stale)).Should().BeFalse();
        (await ProofAsync()).Payload.Should().BeNull();
        (await StoreAsync(reward)).Should().BeTrue();
        (await ProofAsync()).Payload.Should().NotBeNull();
    }

    [Fact]
    public async Task MalformedRecordsDoNotReserveACombatOrAProofId()
    {
        var (_, accepted, reward) = await SeedAsync();
        await using var db = Context();
        var inbox = new CombatProofInbox(db);
        foreach (
            var (route, id, body) in new (string, string, byte[])[]
            {
                ("invalid", accepted.MessageId, accepted.ToByteArray()),
                (CombatProofInbox.AcceptanceRoute, accepted.MessageId, [0x80]),
                (CombatProofInbox.AcceptanceRoute, "", accepted.ToByteArray()),
                (
                    CombatProofInbox.AcceptanceRoute,
                    Guid.NewGuid().ToString(),
                    accepted.ToByteArray()
                ),
            }
        )
            (await inbox.StoreAsync(route, id, body, token)).Should().BeFalse();

        Action<CombatResolved>[] invalidAcceptances =
        [
            a => a.CombatId = "bad",
            a => a.CombatId = Guid.NewGuid().ToString(),
            a => a.RunId = Guid.NewGuid().ToString(),
            a => a.GameSessionId = Guid.NewGuid().ToString(),
            a => a.EncounterId = Guid.NewGuid().ToString(),
            a => a.Floor++,
            a => a.ClearWon(),
            a => a.Won = false,
            a => a.ResolutionSeq = 0,
            a => a.TimeOrigin = "acceptance",
            a => a.CombatEndedAt = null,
            a => a.CombatEndedAt.Nanos = a.OccurredAt.Nanos = -1,
            a => a.CombatEndedAt.Seconds = ++a.OccurredAt.Seconds,
            a => a.Participants.Clear(),
            a => a.Participants[0].KnockedOut = true,
        ];
        foreach (var mutate in invalidAcceptances)
        {
            var bad = accepted.Clone();
            mutate(bad);
            (await StoreAsync(bad)).Should().BeFalse();
        }

        Action<CombatRewardsConfirmed>[] invalidRewards =
        [
            r => r.DungeonAcceptanceId = "bad",
            r => r.Revision = 2,
            r => r.ConfirmedAt = null,
            r => r.ConfirmedAt.Nanos = -1,
        ];
        foreach (var mutate in invalidRewards)
        {
            var bad = reward.Clone();
            mutate(bad);
            (await StoreAsync(bad)).Should().BeFalse();
        }
        (await db.CombatProofs.AnyAsync(token)).Should().BeFalse();
    }

    [Fact]
    public async Task CommittedIdsCannotProveAnotherCombatOrBeReplaced()
    {
        var (_, accepted, reward) = await SeedAsync();
        (await StoreAsync(accepted)).Should().BeTrue();
        (await StoreAsync(reward)).Should().BeTrue();
        var payload = (await ProofAsync()).Payload;
        var (_, other, otherReward) = await SeedAsync();
        other.MessageId = accepted.MessageId;
        otherReward.RewardsConfirmationId = reward.RewardsConfirmationId;
        (await StoreAsync(other)).Should().BeFalse();
        (await StoreAsync(otherReward)).Should().BeFalse();
        reward.RewardsConfirmationId = Guid.NewGuid().ToString();
        accepted.MessageId = Guid.NewGuid().ToString();
        (await StoreAsync(accepted)).Should().BeFalse();
        (await StoreAsync(reward)).Should().BeFalse();
        (await ProofAsync()).Payload.Should().Equal(payload);
    }

    [Fact]
    public async Task MissingHistoricalMonsterDefinition_CannotBeInferredFromTodaysBestiary()
    {
        var (_, accepted, reward) = await SeedAsync(legacy: true);
        (await StoreAsync(accepted)).Should().BeFalse();
        (await StoreAsync(reward)).Should().BeFalse();
        await using var db = Context();
        (await db.CombatProofs.AnyAsync(token)).Should().BeFalse();
    }

    [Fact]
    public async Task QueueDelivery_ConfirmsTheExactPersistedCompletion()
    {
        var address = Environment.GetEnvironmentVariable("COMBAT_TEST_RABBITMQ_CONNECTION");
        if (string.IsNullOrEmpty(address))
        {
            Assert.Skip("Set COMBAT_TEST_RABBITMQ_CONNECTION for broker verification.");
            return;
        }
        var (_, accepted, reward) = await PlayAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = timeout.Token;
        var factory = new ConnectionFactory { Uri = new Uri(address) };
        await using var connection = await factory.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        string exchange = $"combat-proof-{Guid.NewGuid():N}";
        await channel.ExchangeDeclareAsync(
            exchange,
            ExchangeType.Topic,
            autoDelete: true,
            cancellationToken: ct
        );
        var options = new RabbitMqOptions
        {
            HostName = factory.HostName,
            Port = factory.Port,
            UserName = factory.UserName,
            Password = factory.Password,
            VirtualHost = factory.VirtualHost,
            ExchangeName = exchange,
            ConsumeCombatProofs = true,
            PublishEvidence = true,
            EvidenceBatchBytes = 2048,
            PublishBestiary = true,
            DungeonAcceptanceQueueName = $"dungeon-{Guid.NewGuid():N}",
            RewardConfirmationQueueName = $"reward-{Guid.NewGuid():N}",
        };
        var outgoing = await channel.QueueDeclareAsync(cancellationToken: ct);
        var details = await channel.QueueDeclareAsync(cancellationToken: ct);
        await channel.QueueBindAsync(
            details.QueueName,
            exchange,
            CombatEvidence.EventType + ".v1",
            cancellationToken: ct
        );
        var log = new Mock<ILogger<CombatProofWorker>>();
        await using var services = new ServiceCollection()
            .AddDbContext<CombatDbContext>(o => o.UseNpgsql(database.ConnectionString))
            .AddSingleton(Options.Create(options))
            .AddScoped<CombatProofInbox>()
            .BuildServiceProvider();
        using var worker = new CombatProofWorker(
            services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(options),
            new SystemClock(),
            log.Object
        );
        try
        {
            await SendAsync(
                options.DungeonAcceptanceQueueName,
                CombatProofInbox.AcceptanceRoute,
                accepted.MessageId,
                accepted
            );
            await SendAsync(
                options.RewardConfirmationQueueName,
                CombatProofInbox.ConfirmationRoute,
                reward.RewardsConfirmationId,
                reward
            );
            await worker.StartAsync(ct);
            // Without a binding the broker must return the message. The outbox
            // keeps the original payload for the retry after the binding appears.
            while (
                !log.Invocations.Any(entry =>
                    entry.Arguments.Any(x => x is PublishException { IsReturn: true })
                )
            )
                await Task.Delay(50, ct);
            var pending = await ProofAsync();
            pending.PublishedAt.Should().BeNull();
            await channel.QueueBindAsync(
                outgoing.QueueName,
                exchange,
                CombatCompletion.EventType + ".v1",
                cancellationToken: ct
            );
            BasicGetResult? delivered;
            while (
                (delivered = await channel.BasicGetAsync(outgoing.QueueName, autoAck: true, ct))
                    is null
            )
                await Task.Delay(50, ct);
            delivered.BasicProperties.MessageId.Should().Be(pending.MessageId.ToString());
            delivered.BasicProperties.Persistent.Should().BeTrue();
            delivered.Body.ToArray().Should().Equal(pending.Payload);
            var records = new List<EvidenceRecord>();
            var ids = new HashSet<string>();
            do
            {
                while (
                    (delivered = await channel.BasicGetAsync(details.QueueName, autoAck: true, ct))
                        is null
                )
                    await Task.Delay(50, ct);
                var part = GameEventEnvelope.Parser.ParseFrom(delivered.Body.Span);
                GameEventContract.Validate(part).Should().BeEmpty();
                part.CausationId.Should().Be(pending.MessageId.ToString());
                delivered.BasicProperties.MessageId.Should().Be(part.MessageId);
                ids.Add(part.MessageId).Should().BeTrue();
                delivered.Body.Length.Should().BeLessThanOrEqualTo(options.EvidenceBatchBytes);
                records.AddRange(part.TypedEvidence.Records);
            } while (delivered.BasicProperties.MessageId != pending.EvidenceMessageId.ToString());
            ids.Count.Should().BeGreaterThan(1);
            records.First().C01.Should().NotBeNull();
            var closure = records.Last().C10;
            closure.Complete.Should().BeTrue();
            records.Count(e => e.C08 is not null).Should().Be((int)closure.EffectCount);
            records.Count(e => e.C07 is not null).Should().Be((int)closure.ActionCount);
            delivered.BasicProperties.MessageId.Should().Be(pending.EvidenceMessageId.ToString());
            delivered.BasicProperties.Persistent.Should().BeTrue();
            delivered.Body.ToArray().Should().Equal(pending.EvidencePayload);
            while ((await ProofAsync()).EvidencePublishedAt is null)
                await Task.Delay(50, ct);
            (await ProofAsync()).PublishedAt.Should().NotBeNull();
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            await channel.QueueDeleteAsync(
                options.DungeonAcceptanceQueueName,
                cancellationToken: CancellationToken.None
            );
            await channel.QueueDeleteAsync(
                options.RewardConfirmationQueueName,
                cancellationToken: CancellationToken.None
            );
        }

        async Task SendAsync(string queue, string route, string id, IMessage item)
        {
            await channel.QueueDeclareAsync(
                queue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                cancellationToken: ct
            );
            await channel.QueueBindAsync(queue, exchange, route, cancellationToken: ct);
            if (route == CombatProofInbox.AcceptanceRoute)
                await channel.BasicPublishAsync(
                    exchange,
                    route,
                    true,
                    new BasicProperties { MessageId = id },
                    new byte[] { 0x80 },
                    ct
                );
            await channel.BasicPublishAsync(
                exchange,
                route,
                true,
                new BasicProperties { MessageId = id },
                item.ToByteArray(),
                ct
            );
        }
    }

    private async Task<bool> StoreAsync(IMessage message)
    {
        await using var db = Context();
        var (route, id) = message is CombatResolved accepted
            ? (CombatProofInbox.AcceptanceRoute, accepted.MessageId)
            : (
                CombatProofInbox.ConfirmationRoute,
                ((CombatRewardsConfirmed)message).RewardsConfirmationId
            );
        return await new CombatProofInbox(db).StoreAsync(route, id, message.ToByteArray(), token);
    }

    private async Task<CombatProofRecord> ProofAsync()
    {
        await using var db = Context();
        return await db.CombatProofs.AsNoTracking().SingleAsync(token);
    }

    private async Task<(CombatInstanceRecord, CombatResolved, CombatRewardsConfirmed)> SeedAsync(
        bool won = true,
        bool legacy = false
    )
    {
        var ended = DateTimeOffset.FromUnixTimeSeconds(1765000100);
        var combat = new CombatInstanceRecord
        {
            CombatId = Guid.NewGuid(),
            CommandId = Guid.NewGuid(),
            SessionId = Guid.NewGuid(),
            EncounterId = Guid.NewGuid(),
            RunId = Guid.NewGuid(),
            EncounterType = EncounterType.Boss,
            Status = CombatStatus.Completed,
            StartedAt = ended.AddMinutes(-1),
            EndedAt = ended,
            Result = won ? Result.Victory : Result.Defeat,
            Floor = 3,
            Turn = 7,
            SpectatorPlayerIdsJson = $"[\"{Guid.NewGuid()}\"]",
        };
        var accepted = new CombatResolved
        {
            MessageId = Guid.NewGuid().ToString(),
            CombatId = combat.CombatId.ToString(),
            RunId = combat.RunId.ToString(),
            GameSessionId = combat.SessionId.ToString(),
            EncounterId = combat.EncounterId.ToString(),
            DungeonLevel = 1,
            Floor = combat.Floor,
            Won = won,
            PartySize = 3,
            ResolutionSeq = 1,
            OccurredAt = Timestamp.FromDateTimeOffset(ended),
            CombatEndedAt = Timestamp.FromDateTimeOffset(ended),
            TimeOrigin = "combat",
        };
        foreach (bool ko in new[] { !won, true })
        {
            var hero = new CombatFighterRecord
            {
                Order = combat.Fighters.Count,
                Type = FighterType.Hero,
                FighterId = Guid.NewGuid(),
                ExternalId = Guid.NewGuid(),
                OwnerPlayerId = Guid.NewGuid(),
                CurrentHp = ko ? 0 : 28,
                MaxHp = 35,
                CurrentMana = 7,
                State = ko ? FighterState.KnockedOut : FighterState.Active,
            };
            combat.Fighters.Add(hero);
            accepted.Participants.Add(
                new CombatParticipant
                {
                    HeroId = hero.ExternalId.ToString(),
                    PlayerId = hero.OwnerPlayerId.ToString(),
                    StateKnown = true,
                    KnockedOut = ko,
                }
            );
        }
        foreach (
            var rank in new[] { MonsterClass.Boss, MonsterClass.SubBoss, MonsterClass.Ordinary }
        )
            combat.Fighters.Add(
                new CombatFighterRecord
                {
                    Order = combat.Fighters.Count,
                    Type = FighterType.Monster,
                    FighterId = Guid.NewGuid(),
                    ExternalId = Guid.NewGuid(),
                    MonsterDefinitionId = legacy ? null : Guid.NewGuid(),
                    MonsterClass = rank,
                    Level = 3,
                    State = won ? FighterState.KnockedOut : FighterState.Active,
                }
            );
        var reward = new CombatRewardsConfirmed
        {
            RewardsConfirmationId = Guid.NewGuid().ToString(),
            CombatId = accepted.CombatId,
            RunId = accepted.RunId,
            DungeonAcceptanceId = accepted.MessageId,
            ConfirmedAt = Timestamp.FromDateTimeOffset(ended.AddMinutes(1)),
            Revision = 1,
            Status = CombatRewardStatus.RollRecorded,
        };
        await using var db = Context();
        db.Add(combat);
        await db.SaveChangesAsync(token);
        return (combat, accepted, reward);
    }
}
