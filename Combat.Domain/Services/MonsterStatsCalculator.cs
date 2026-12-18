using Combat.Domain.Entities;
using Combat.Domain.ValueObjects;

namespace Combat.Domain.Services;

/// <summary>
/// Applies the floor, the NG+ and the party size to the base statistics of a monster definition.
/// The rule belongs to the business model, so both monster generation use cases share it.
/// </summary>
public static class MonsterStatsCalculator
{
    /// <summary>
    /// Each stat is base × (1 + floor% × (floor − 1)) × (1 + NG+% × newGamePlus) × party
    /// multiplier, rounded half away from zero, at least 1.
    /// </summary>
    /// <param name="newGamePlus">0 for the first dungeon level.</param>
    public static MonsterStats Calculate(
        MonsterDefinition definition,
        int floor,
        int newGamePlus,
        int playerCount,
        int floorStatPercent,
        int newGamePlusStatPercent,
        int additionalPlayerStatMultiplier
    )
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(floor);
        ArgumentOutOfRangeException.ThrowIfNegative(newGamePlus);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(playerCount);
        ArgumentOutOfRangeException.ThrowIfNegative(floorStatPercent);
        ArgumentOutOfRangeException.ThrowIfNegative(newGamePlusStatPercent);
        ArgumentOutOfRangeException.ThrowIfNegative(additionalPlayerStatMultiplier);

        // Decimal keeps the percentages exact, so a .5 always rounds the same way.
        decimal multiplier =
            (1 + floorStatPercent / 100m * (floor - 1))
            * (1 + newGamePlusStatPercent / 100m * newGamePlus)
            * (1 + ((playerCount - 1) * additionalPlayerStatMultiplier));

        return new MonsterStats(
            Scale(definition.BaseHealth, multiplier),
            Scale(definition.BaseAttack, multiplier),
            Scale(definition.BaseDefense, multiplier),
            Scale(definition.BaseSpeed, multiplier)
        );
    }

    // The int conversion throws OverflowException instead of wrapping.
    private static int Scale(int baseValue, decimal multiplier) =>
        Math.Max(1, (int)Math.Round(baseValue * multiplier, MidpointRounding.AwayFromZero));
}
