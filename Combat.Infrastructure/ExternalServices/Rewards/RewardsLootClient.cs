using Combat.Application.Exceptions;
using Combat.Application.Ports;
using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Reward.Contracts.V1;

namespace Combat.Infrastructure.ExternalServices.Rewards;

/// <summary>Calls the Rewards steps of the end-of-combat saga over internal gRPC.</summary>
public sealed class RewardsLootClient(
    RewardEnemyLootService.RewardEnemyLootServiceClient client,
    IOptions<RewardsServiceOptions> options,
    IConfiguration configuration
) : ICombatLootClient
{
    private const string ServiceName = "Rewards";

    public async Task<LootReservation> ReserveAsync(
        LootReservationRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var grpcRequest = new GrantEnemyLootRequest
        {
            RunId = request.RunId.ToString(),
            EnemyId = request.EnemyId.ToString(),
            EnemyKind =
                request.EnemyKind == LootEnemyKind.Boss ? EnemyKind.Boss : EnemyKind.Monster,
            LootTableId = (
                request.EnemyKind == LootEnemyKind.Boss
                    ? options.Value.BossLootTableId
                    : options.Value.MonsterLootTableId
            ).ToString(),
            // Only won combats reserve loot.
            CombatResult = CombatResult.Won,
        };
        // Combat knows the heroes, not their players: player_id stays empty.
        grpcRequest.Participants.AddRange(
            request.Participants.Select(participant => new EnemyLootParticipant
            {
                HeroId = participant.HeroId.ToString(),
                Status = participant.IsKnockedOut
                    ? ParticipantStatus.Dead
                    : ParticipantStatus.Active,
            })
        );

        EnemyLootReply reply = await CallAsync(() =>
            client.ReserveEnemyLootAsync(grpcRequest, CreateCallOptions(cancellationToken))
                .ResponseAsync
        );

        return new LootReservation(
            request.EnemyId,
            [.. reply.HeroLoots.Select(loot => Guid.Parse(loot.HeroId))],
            [.. reply.FullInventoryHeroIds.Select(Guid.Parse)]
        );
    }

    public async Task ConfirmAsync(
        Guid runId,
        IReadOnlyList<Guid> enemyIds,
        CancellationToken cancellationToken
    )
    {
        SettleEnemyLootRequest request = CreateSettlement(runId, enemyIds);
        await CallAsync(() =>
            client.ConfirmEnemyLootAsync(request, CreateCallOptions(cancellationToken))
                .ResponseAsync
        );
    }

    public async Task ReleaseAsync(
        Guid runId,
        IReadOnlyList<Guid> enemyIds,
        CancellationToken cancellationToken
    )
    {
        SettleEnemyLootRequest request = CreateSettlement(runId, enemyIds);
        await CallAsync(() =>
            client.ReleaseEnemyLootAsync(request, CreateCallOptions(cancellationToken))
                .ResponseAsync
        );
    }

    private static SettleEnemyLootRequest CreateSettlement(Guid runId, IReadOnlyList<Guid> enemyIds)
    {
        var request = new SettleEnemyLootRequest { RunId = runId.ToString() };
        request.EnemyIds.AddRange(enemyIds.Select(enemyId => enemyId.ToString()));
        return request;
    }

    private CallOptions CreateCallOptions(CancellationToken cancellationToken) =>
        new(
            deadline: DateTime.UtcNow.AddSeconds(
                configuration.GetValue("Grpc:Rewards:TimeoutSeconds", 5)
            ),
            cancellationToken: cancellationToken
        );

    // Definitive refusals end the step; anything else is retried by the saga.
    private static async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (RpcException exception)
            when (exception.StatusCode
                    is StatusCode.FailedPrecondition
                        or StatusCode.InvalidArgument
                        or StatusCode.NotFound
            )
        {
            throw new CombatLootRejectedException(exception.Status.Detail, exception);
        }
        catch (RpcException exception)
            when (exception.StatusCode
                    is StatusCode.Unavailable
                        or StatusCode.DeadlineExceeded
                        or StatusCode.Aborted
                        or StatusCode.Internal
                        or StatusCode.Unknown
            )
        {
            throw new ExternalServiceUnavailableException(ServiceName, exception);
        }
    }
}
