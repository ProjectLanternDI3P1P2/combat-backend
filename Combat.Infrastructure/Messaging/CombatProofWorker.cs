using Combat.Domain.Services;
using Combat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Combat.Infrastructure.Messaging;

public sealed class CombatProofWorker(
    IServiceScopeFactory scopes,
    IOptions<RabbitMqOptions> options,
    IClock clock,
    ILogger<CombatProofWorker> logger
) : BackgroundService
{
    private readonly RabbitMqOptions settings = options.Value;

    // The detail binding may be deployed later. Its returns and retries must
    // never interrupt the established C05 route or proof ingestion.
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var proofs = RunAsync(ProcessProofsAsync, stoppingToken);
        if (settings.PublishBestiary)
            proofs = Task.WhenAll(
                proofs,
                RunAsync(PublishBestiaryAsync, stoppingToken, TimeSpan.FromSeconds(15))
            );
        if (!settings.PublishEvidence)
            return proofs;
        return Task.WhenAll(
            proofs,
            RunAsync((channel, ct) => PublishAsync(channel, true, ct), stoppingToken)
        );
    }

    private async Task RunAsync(
        Func<IChannel, CancellationToken, Task<bool>> process,
        CancellationToken stoppingToken,
        TimeSpan? idleDelay = null
    )
    {
        var factory = new ConnectionFactory
        {
            HostName = settings.HostName,
            Port = settings.Port,
            VirtualHost = settings.VirtualHost,
            UserName = settings.UserName,
            Password = settings.Password,
            AutomaticRecoveryEnabled = false,
        };
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(
                    new CreateChannelOptions(true, true),
                    stoppingToken
                );
                while (!stoppingToken.IsCancellationRequested)
                {
                    if (!await process(channel, stoppingToken))
                        await Task.Delay(
                            idleDelay ?? TimeSpan.FromMilliseconds(500),
                            stoppingToken
                        );
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Combat proof delivery interrupted, retrying");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task<bool> PublishBestiaryAsync(IChannel channel, CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CombatDbContext>();
        return await Bestiary.PublishNextAsync(
            db,
            channel,
            settings.ExchangeName,
            clock.UtcNow,
            token
        );
    }

    private async Task<bool> ProcessProofsAsync(IChannel channel, CancellationToken token)
    {
        bool accepted = await ReceiveAsync(
            channel,
            settings.DungeonAcceptanceQueueName,
            CombatProofInbox.AcceptanceRoute,
            token
        );
        bool confirmed = await ReceiveAsync(
            channel,
            settings.RewardConfirmationQueueName,
            CombatProofInbox.ConfirmationRoute,
            token
        );
        bool published = await PublishAsync(channel, false, token);
        return accepted || confirmed || published;
    }

    private async Task<bool> ReceiveAsync(
        IChannel channel,
        string queue,
        string route,
        CancellationToken token
    )
    {
        var item = await channel.BasicGetAsync(queue, autoAck: false, token);
        if (item is null)
            return false;
        await using var scope = scopes.CreateAsyncScope();
        var inbox = scope.ServiceProvider.GetRequiredService<CombatProofInbox>();
        if (
            item.RoutingKey != route
            || !await inbox.StoreAsync(route, item.BasicProperties.MessageId, item.Body, token)
        )
        {
            logger.LogWarning(
                "Rejected conflicting or malformed proof {MessageId} on {Queue}",
                item.BasicProperties.MessageId,
                queue
            );
            await channel.BasicRejectAsync(item.DeliveryTag, requeue: false, token);
        }
        else
            await channel.BasicAckAsync(item.DeliveryTag, multiple: false, token);
        return true;
    }

    private sealed record PendingPart(Guid Id, byte[] Body);

    private async Task<bool> PublishAsync(IChannel channel, bool evidence, CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CombatDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var row = await db
            .CombatProofs.FromSqlRaw(
                evidence
                    ? """
                    SELECT * FROM "CombatProofs" WHERE "EvidencePayload" IS NOT NULL
                      AND "PublishedAt" IS NOT NULL AND "EvidencePublishedAt" IS NULL
                    ORDER BY "CombatId" FOR UPDATE SKIP LOCKED LIMIT 1
                    """
                    : """
                    SELECT * FROM "CombatProofs" WHERE "Payload" IS NOT NULL AND "PublishedAt" IS NULL
                    ORDER BY "CombatId" FOR UPDATE SKIP LOCKED LIMIT 1
                    """
            )
            .SingleOrDefaultAsync(token);
        if (row is null)
            return false;
        // The parent row lock serializes publishers for this combat, including retries.
        var part = evidence
            ? await db
                .Database.SqlQuery<PendingPart>(
                    $"""
                    SELECT message_id AS "Id", payload AS "Body" FROM combat_evidence_parts
                    WHERE combat_id={row.CombatId} AND published_at IS NULL
                    ORDER BY part_number LIMIT 1
                    """
                )
                .SingleOrDefaultAsync(token)
            : null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await channel.BasicPublishAsync(
            settings.ExchangeName,
            (evidence ? CombatEvidence.EventType : CombatCompletion.EventType) + ".v1",
            mandatory: true,
            basicProperties: new BasicProperties
            {
                MessageId = (
                    part?.Id ?? (evidence ? row.EvidenceMessageId : row.MessageId)!.Value
                ).ToString("D"),
                Persistent = true,
                ContentType = "application/x-protobuf",
            },
            body: part?.Body ?? (evidence ? row.EvidencePayload! : row.Payload!),
            cancellationToken: timeout.Token
        );
        if (part is not null)
            await db.Database.ExecuteSqlAsync(
                $"UPDATE combat_evidence_parts SET published_at={clock.UtcNow} WHERE message_id={part.Id}",
                token
            );
        else if (evidence)
            row.EvidencePublishedAt = clock.UtcNow;
        else
            row.PublishedAt = clock.UtcNow;
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        return true;
    }
}
