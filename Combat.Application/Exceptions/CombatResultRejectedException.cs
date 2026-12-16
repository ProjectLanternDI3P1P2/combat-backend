namespace Combat.Application.Exceptions;

/// <summary>
/// Dungeon refused a combat result for good (unknown or closed run, invalid report):
/// retrying it would not change the answer.
/// </summary>
public sealed class CombatResultRejectedException(
    Guid combatId,
    string reason,
    Exception? innerException = null
) : Exception($"Dungeon refused the result of combat '{combatId}': {reason}", innerException)
{
    public Guid CombatId { get; } = combatId;
}
