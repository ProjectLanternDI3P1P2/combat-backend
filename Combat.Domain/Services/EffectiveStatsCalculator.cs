using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;

namespace Combat.Domain.Services;

/// <summary>
/// Computes the stats a fighter enters the combat with:
/// <c>(base + sum of the flat modifiers) x (1 + sum of the percentages)</c>.
/// </summary>
/// <remarks>
/// Percentages are summed, not compounded, so the order of the modifiers never matters.
/// The result is rounded to the nearest integer (a half goes up) and is never negative.
/// </remarks>
public static class EffectiveStatsCalculator
{
    public static FighterStats Calculate(
        FighterStats baseStats,
        IReadOnlyCollection<StatModifier> modifiers
    )
    {
        ArgumentNullException.ThrowIfNull(baseStats);
        ArgumentNullException.ThrowIfNull(modifiers);

        return new FighterStats(
            Apply(baseStats.Attack, FighterStat.Attack, modifiers),
            Apply(baseStats.Defense, FighterStat.Defense, modifiers),
            Apply(baseStats.Speed, FighterStat.Speed, modifiers)
        );
    }

    private static int Apply(
        int baseValue,
        FighterStat stat,
        IReadOnlyCollection<StatModifier> modifiers
    )
    {
        double flat = Sum(modifiers, stat, percent: false);
        double percent = Sum(modifiers, stat, percent: true);

        // Each factor is bounded on its own: two negative factors would give a positive stat.
        double total = Math.Max(0, baseValue + flat) * Math.Max(0, 100 + percent) / 100;
        return (int)Math.Min(int.MaxValue, Math.Round(total, MidpointRounding.AwayFromZero));
    }

    private static double Sum(
        IReadOnlyCollection<StatModifier> modifiers,
        FighterStat stat,
        bool percent
    ) =>
        modifiers
            .Where(modifier => modifier.Stat == stat && modifier.Percent == percent)
            .Sum(modifier => modifier.Value);
}
