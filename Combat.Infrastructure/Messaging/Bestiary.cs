using Combat.Infrastructure.Messaging.Evidence;
using Combat.Infrastructure.Persistence;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace Combat.Infrastructure.Messaging;

public static class Bestiary
{
    public const string EventType = "combat.bestiary-published";

    private sealed record Revision(Guid Id, DateTimeOffset Effective, string Body);

    internal static async Task<uint> VersionAtAsync(
        CombatDbContext db,
        DateTimeOffset started,
        CancellationToken token
    ) =>
        checked(
            (uint)
                await db
                    .Database.SqlQuery<int>(
                        $"""
                        SELECT coalesce(max(version),1) AS "Value" FROM combat_bestiary WHERE valid_from <= {started}
                        """
                    )
                    .SingleAsync(token)
        );

    public static async Task<bool> PublishNextAsync(
        CombatDbContext db,
        IChannel channel,
        string exchange,
        DateTimeOffset observed,
        CancellationToken token
    )
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var next = await db
            .Database.SqlQueryRaw<Revision>(
                """
                SELECT message_id AS "Id",valid_from AS "Effective",
                    jsonb_build_object('event','C11','version',version::text,
                       'valid_from',to_char(valid_from AT TIME ZONE 'UTC','YYYY-MM-DD"T"HH24:MI:SS.US"Z"'),'monsters',monsters)::text AS "Body"
                FROM combat_bestiary WHERE published_at IS NULL
                ORDER BY version FOR UPDATE SKIP LOCKED LIMIT 1
                """
            )
            .SingleOrDefaultAsync(token);
        if (next is null)
            return false;

        var id = next.Id.ToString("D");
        var message = new GameEventEnvelope
        {
            EnvelopeVersion = 1,
            EventVersion = 1,
            ProducerSquad = ProducerSquad.Combat,
            EventType = EventType,
            OccurredAt = Timestamp.FromDateTimeOffset(next.Effective),
            MessageId = id,
            TransactionId = id,
            CorrelationId = id,
            ContextRecord = new ContextRecord { RecordJson = next.Body },
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await channel.BasicPublishAsync(
            exchange,
            EventType + ".v1",
            mandatory: true,
            basicProperties: new BasicProperties
            {
                MessageId = id,
                Persistent = true,
                ContentType = "application/x-protobuf",
            },
            body: message.ToByteArray(),
            cancellationToken: timeout.Token
        );
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE combat_bestiary SET published_at={observed} WHERE message_id={next.Id}
            """,
            token
        );
        await tx.CommitAsync(token);
        return true;
    }
}
