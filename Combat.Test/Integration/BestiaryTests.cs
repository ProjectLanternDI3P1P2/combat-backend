using System.Text.Json;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Infrastructure.Messaging;
using Combat.Infrastructure.Messaging.Evidence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Combat.Test.Integration;

public sealed partial class CombatProofTests
{
    [Fact]
    public async Task Bestiary_OnlyVersionsChangesToThePopulationAtCommit()
    {
        await using var db = Context();
        async Task<int> Versions() =>
            await db
                .Database.SqlQueryRaw<int>(
                    """SELECT count(*)::int AS "Value" FROM combat_bestiary"""
                )
                .SingleAsync(token);
        (await Versions()).Should().Be(0);
        var boss = new MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Name = "Boss",
            Class = MonsterClass.Boss,
        };
        db.MonsterDefinitions.AddRange(
            boss,
            new MonsterDefinition
            {
                Id = Guid.NewGuid(),
                Name = "Mob",
                Class = MonsterClass.Ordinary,
            }
        );
        await db.SaveChangesAsync(token);
        (await Versions()).Should().Be(1);
        boss.Name = "Updated";
        await db.SaveChangesAsync(token);
        (await Versions()).Should().Be(1);
        boss.Class = MonsterClass.SubBoss;
        await db.SaveChangesAsync(token);
        (await Versions()).Should().Be(2);

        await using (var tx = await db.Database.BeginTransactionAsync(token))
        {
            await db.MonsterDefinitions.ExecuteDeleteAsync(token);
            await tx.RollbackAsync(token);
        }
        (await Versions()).Should().Be(2);
        await db.MonsterDefinitions.ExecuteDeleteAsync(token);
        (await Versions()).Should().Be(3);
        var sizes = await db
            .Database.SqlQueryRaw<int>(
                """
                SELECT jsonb_array_length(monsters) AS "Value" FROM combat_bestiary ORDER BY version
                """
            )
            .ToListAsync(token);
        sizes.Should().Equal(2, 2, 0);
    }

    [Fact]
    public async Task Bestiary_RetryAfterMissingRoutePreservesTheOriginalVersionAndMessageId()
    {
        var address = Environment.GetEnvironmentVariable("COMBAT_TEST_RABBITMQ_CONNECTION");
        if (string.IsNullOrEmpty(address))
        {
            Assert.Skip("Requires a test broker.");
            return;
        }
        await using var db = Context();
        var boss = new MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Name = "Boss",
            Class = MonsterClass.Boss,
        };
        db.MonsterDefinitions.Add(boss);
        await db.SaveChangesAsync(token);
        var firstId = await db
            .Database.SqlQueryRaw<Guid>("""SELECT message_id AS "Value" FROM combat_bestiary""")
            .SingleAsync(token);
        var factory = new ConnectionFactory { Uri = new Uri(address) };
        await using var connection = await factory.CreateConnectionAsync(token);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(true, true),
            token
        );
        var exchange = $"test-bestiary-{Guid.NewGuid():N}";
        await channel.ExchangeDeclareAsync(
            exchange,
            ExchangeType.Topic,
            autoDelete: true,
            cancellationToken: token
        );
        Task<bool> SendAsync() =>
            Bestiary.PublishNextAsync(db, channel, exchange, DateTimeOffset.UtcNow, token);
        await Assert.ThrowsAnyAsync<PublishException>(SendAsync);
        boss.Class = MonsterClass.SubBoss;
        await db.SaveChangesAsync(token);
        var queue = await channel.QueueDeclareAsync(cancellationToken: token);
        await channel.QueueBindAsync(
            queue.QueueName,
            exchange,
            Bestiary.EventType + ".v1",
            cancellationToken: token
        );
        async Task<GameEventEnvelope> ReadAsync()
        {
            (await SendAsync()).Should().BeTrue();
            var delivery = await channel.BasicGetAsync(queue.QueueName, true, token);
            var message = GameEventEnvelope.Parser.ParseFrom(delivery!.Body.Span);
            delivery.BasicProperties.MessageId.Should().Be(message.MessageId);
            delivery.BasicProperties.Persistent.Should().BeTrue();
            message.EventType.Should().Be(Bestiary.EventType);
            return message;
        }
        var original = await ReadAsync();
        original.MessageId.Should().Be(firstId.ToString());
        using var v2 = JsonDocument.Parse(original.ContextRecord.RecordJson);
        v2.RootElement.GetProperty("valid_from")
            .GetDateTimeOffset()
            .Should()
            .Be(original.OccurredAt.ToDateTimeOffset());
        v2.RootElement.GetProperty("version").GetString().Should().Be("2");
        v2.RootElement.GetProperty("monsters")[0]
            .GetProperty("rank")
            .GetString()
            .Should()
            .Be("boss");
        var revised = await ReadAsync();
        revised.MessageId.Should().NotBe(original.MessageId);
        using var v3 = JsonDocument.Parse(revised.ContextRecord.RecordJson);
        v3.RootElement.GetProperty("version").GetString().Should().Be("3");
        v3.RootElement.GetProperty("monsters")[0]
            .GetProperty("rank")
            .GetString()
            .Should()
            .Be("mini_boss");
        (await SendAsync()).Should().BeFalse();
    }
}
