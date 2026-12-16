using Combat.Application.Exceptions;
using Combat.Application.Ports;
using Microsoft.Extensions.Options;
using ILogger = Serilog.ILogger;

namespace Combat.Infrastructure.ExternalServices.Rewards;

/// <summary>
/// Local development only (mock fallback enabled): when Rewards is down, the saga goes on
/// without loot instead of retrying forever. Never enabled in a committed configuration.
/// </summary>
public sealed class FallbackCombatLootClient(
    ICombatLootClient realClient,
    IOptions<RewardsServiceOptions> options,
    ILogger logger
) : ICombatLootClient
{
    public async Task<LootReservation> ReserveAsync(
        LootReservationRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await realClient.ReserveAsync(request, cancellationToken);
        }
        catch (ExternalServiceUnavailableException exception)
            when (options.Value.IsMockFallbackEnabled)
        {
            logger.Warning(
                exception,
                "Rewards service unavailable, no loot reserved for enemy {EnemyId}.",
                request.EnemyId
            );
            return new LootReservation(request.EnemyId, [], []);
        }
    }

    public Task ConfirmAsync(
        Guid runId,
        IReadOnlyList<Guid> enemyIds,
        CancellationToken cancellationToken
    ) => IgnoreWhenUnavailableAsync(realClient.ConfirmAsync(runId, enemyIds, cancellationToken));

    public Task ReleaseAsync(
        Guid runId,
        IReadOnlyList<Guid> enemyIds,
        CancellationToken cancellationToken
    ) => IgnoreWhenUnavailableAsync(realClient.ReleaseAsync(runId, enemyIds, cancellationToken));

    private async Task IgnoreWhenUnavailableAsync(Task call)
    {
        try
        {
            await call;
        }
        catch (ExternalServiceUnavailableException exception)
            when (options.Value.IsMockFallbackEnabled)
        {
            logger.Warning(exception, "Rewards service unavailable, loot settlement skipped.");
        }
    }
}
