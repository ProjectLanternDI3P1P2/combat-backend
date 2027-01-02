using Combat.Domain.Entities;

namespace Combat.Domain.Repositories;

public interface ICombatInstanceRepository
{
    /// <summary>
    /// Makes every other creation for the same encounter wait for the end of the current
    /// transaction: several players reach the fight at once, and Dungeon asks for it from each.
    /// </summary>
    Task LockEncounterAsync(Guid encounterId, CancellationToken cancellationToken);

    /// <summary>Returns the combat created by the given command, or null when it does not exist yet.</summary>
    Task<CombatInstance?> GetByCommandIdAsync(Guid commandId, CancellationToken cancellationToken);

    /// <summary>Returns the combat created for the given encounter, or null when it does not exist yet.</summary>
    Task<CombatInstance?> GetByEncounterIdAsync(
        Guid encounterId,
        CancellationToken cancellationToken
    );

    Task<CombatInstance?> GetByIdAsync(Guid combatId, CancellationToken cancellationToken);

    /// <summary>Read-only history of one dungeon run, oldest combat first.</summary>
    Task<IReadOnlyList<CombatInstance>> GetByRunIdAsync(
        Guid runId,
        CancellationToken cancellationToken
    );

    Task<bool> HasSpentLastStandAsync(Guid runId, Guid heroId, CancellationToken cancellationToken);

    Task AddAsync(CombatInstance combat, CancellationToken cancellationToken);

    /// <summary>Copies the state of a loaded combat onto its stored row (saved by the command).</summary>
    Task UpdateAsync(CombatInstance combat, CancellationToken cancellationToken);

    /// <summary>Active combats whose hero turn is overdue at <paramref name="now"/>, oldest deadline first.</summary>
    Task<IReadOnlyList<Guid>> ListOverdueAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken
    );

    /// <summary>Finished combats whose result Dungeon has not acknowledged yet, oldest first.</summary>
    Task<IReadOnlyList<Guid>> ListPendingResultReportsAsync(
        int limit,
        CancellationToken cancellationToken
    );
}
