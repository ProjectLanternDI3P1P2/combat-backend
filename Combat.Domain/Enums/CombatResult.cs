namespace Combat.Domain.Enums;

/// <summary>How a finished combat ended.</summary>
public enum CombatResult
{
    Victory,
    Defeat,

    /// <summary>
    /// No longer produced: a combat ends in victory or defeat. Kept so that the combats recorded
    /// while the party could still flee are read as they were.
    /// </summary>
    Fled,
}
