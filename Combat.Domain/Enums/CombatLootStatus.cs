namespace Combat.Domain.Enums;

/// <summary>
/// Where a won combat stands in the end-of-combat saga that hands out its loot
/// (ADR-0038). Combat orchestrates it: reserve the loot in Rewards, report the result to
/// Dungeon, then confirm the loot, or release it if Dungeon refused the result for good.
/// </summary>
public enum CombatLootStatus
{
    /// <summary>No loot to hand out: lost combat, no dungeon run, or a combat still running.</summary>
    None,

    /// <summary>Won: the loot must be reserved in Rewards before the result is reported.</summary>
    ReservePending,

    /// <summary>Reserved in Rewards; the result is being reported to Dungeon.</summary>
    Reserved,

    /// <summary>Dungeon accepted the result: the reserved loot must be confirmed.</summary>
    ConfirmPending,

    /// <summary>Dungeon refused the result for good: the reserved loot must be released.</summary>
    ReleasePending,

    /// <summary>The loot belongs to the heroes. Final.</summary>
    Confirmed,

    /// <summary>The reservation was compensated. Final.</summary>
    Released,

    /// <summary>Rewards refused the reservation for good: the combat ends without loot. Final.</summary>
    Abandoned,
}
