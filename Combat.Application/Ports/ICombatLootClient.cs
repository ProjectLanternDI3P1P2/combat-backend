namespace Combat.Application.Ports;

/// <summary>
/// Application port for the Rewards steps of the end-of-combat saga: reserve the loot of
/// the defeated enemies, then confirm it or release it (compensation).
/// </summary>
public interface ICombatLootClient
{
    /// <summary>Reserves the loot of one defeated enemy. Replaying returns the same reservation.</summary>
    /// <exception cref="Exceptions.CombatLootRejectedException">Rewards refused the reservation for good.</exception>
    /// <exception cref="Exceptions.ExternalServiceUnavailableException">Rewards cannot be reached.</exception>
    Task<LootReservation> ReserveAsync(
        LootReservationRequest request,
        CancellationToken cancellationToken
    );

    /// <summary>Applies the loot reserved for the given enemies. Idempotent.</summary>
    /// <exception cref="Exceptions.CombatLootRejectedException">Rewards refused for good (loot already released).</exception>
    /// <exception cref="Exceptions.ExternalServiceUnavailableException">Rewards cannot be reached.</exception>
    Task ConfirmAsync(Guid runId, IReadOnlyList<Guid> enemyIds, CancellationToken cancellationToken);

    /// <summary>Releases the loot reserved for the given enemies. Idempotent; unknown enemies are ignored.</summary>
    /// <exception cref="Exceptions.CombatLootRejectedException">Rewards refused for good (loot already confirmed).</exception>
    /// <exception cref="Exceptions.ExternalServiceUnavailableException">Rewards cannot be reached.</exception>
    Task ReleaseAsync(Guid runId, IReadOnlyList<Guid> enemyIds, CancellationToken cancellationToken);
}

public enum LootEnemyKind
{
    Monster,
    Boss,
}

/// <param name="EnemyId">Unique per defeated enemy: it is the idempotency cause in Rewards.</param>
public sealed record LootReservationRequest(
    Guid RunId,
    Guid EnemyId,
    LootEnemyKind EnemyKind,
    IReadOnlyList<LootParticipant> Participants
);

public sealed record LootParticipant(Guid HeroId, bool IsKnockedOut);

/// <param name="FullInventoryHeroIds">Heroes who received nothing because their inventory is full.</param>
public sealed record LootReservation(
    Guid EnemyId,
    IReadOnlyList<Guid> RewardedHeroIds,
    IReadOnlyList<Guid> FullInventoryHeroIds
);
