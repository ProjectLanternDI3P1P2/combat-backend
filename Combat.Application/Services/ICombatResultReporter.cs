namespace Combat.Application.Services;

/// <summary>
/// Runs the end-of-combat saga of finished combats (loot in Rewards, result in Dungeon),
/// outside any transaction.
/// </summary>
public interface ICombatResultReporter
{
    /// <returns>True when every step of the saga is done (now or earlier), false when it must be retried.</returns>
    Task<bool> ReportAsync(Guid combatId, CancellationToken cancellationToken);

    /// <summary>Retries every finished combat whose saga still has a step to run.</summary>
    Task ReportPendingAsync(CancellationToken cancellationToken);
}
