namespace Combat.Application.Exceptions;

/// <summary>Rewards refused a loot operation for good: retrying it would not change the answer.</summary>
public sealed class CombatLootRejectedException(string message, Exception? innerException = null)
    : Exception(message, innerException);
