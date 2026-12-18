namespace Combat.Application.Exceptions;

/// <summary>
/// The caller is not a player of the combat, or acts with a hero it does not own. The message
/// never says which of the two, so a refused caller learns nothing about the combat.
/// </summary>
public sealed class CombatAccessDeniedException(Guid combatId)
    : UnauthorizedAccessException($"Access to combat '{combatId}' is denied.")
{
    public Guid CombatId { get; } = combatId;
}
