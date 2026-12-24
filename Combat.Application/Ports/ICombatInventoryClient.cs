using Combat.Application.Models.HeroCombat;

namespace Combat.Application.Ports;

/// <summary>Application port for the Rewards service operation <c>GetCombatInventorySnapshot</c>.</summary>
public interface ICombatInventoryClient
{
    Task<int> ConsumeAsync(
        Guid heroId,
        Guid runId,
        Guid itemId,
        Guid commandId,
        Guid combatId,
        Guid playerId,
        CancellationToken cancellationToken
    ) => throw new Exceptions.ExternalServiceUnavailableException("Rewards");

    /// <exception cref="Exceptions.ExternalServiceUnavailableException">The Rewards service cannot be reached.</exception>
    Task<CombatInventorySnapshot> GetCombatInventorySnapshotAsync(
        Guid heroId,
        Guid runId,
        CancellationToken cancellationToken
    );
}
