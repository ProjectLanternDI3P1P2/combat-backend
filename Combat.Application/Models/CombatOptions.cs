namespace Combat.Application.Models;

/// <summary>Combat rules read from the "Combat" configuration section.</summary>
public sealed class CombatOptions
{
    public const string SectionName = "Combat";

    /// <summary>
    /// Seconds a hero has to act before the turn is passed. A hero who lets turns pass gets shorter
    /// ones (halved each time, ten seconds at least).
    /// </summary>
    public int TurnDurationSeconds { get; init; } = 60;

    /// <summary>Runs the background timer that passes overdue turns; off for tests.</summary>
    public bool ActiveTimerEnabled { get; init; } = true;

    /// <summary>Seconds between two looks for overdue turns.</summary>
    public int TimerTickSeconds { get; init; } = 1;

    /// <summary>Heroes accepted in one combat.</summary>
    public int MaxHeroes { get; init; } = 4;
}
