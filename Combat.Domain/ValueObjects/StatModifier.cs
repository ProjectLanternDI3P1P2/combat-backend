using Combat.Domain.Enums;

namespace Combat.Domain.ValueObjects;

/// <summary>
/// A permanent change of one combat stat for the whole fight: a buff when the value is
/// positive, a debuff when it is negative. Temporary changes are <see cref="FighterEffect"/>.
/// </summary>
public sealed record StatModifier
{
    /// <param name="percent">
    /// True: <paramref name="value"/> is in percentage points (10 means +10 %).
    /// False: it is in stat points.
    /// </param>
    public StatModifier(FighterStat stat, bool percent, double value, StatModifierSource source)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "The value must be finite.");
        }

        Stat = stat;
        Percent = percent;
        Value = value;
        Source = source;
    }

    public FighterStat Stat { get; }
    public bool Percent { get; }
    public double Value { get; }
    public StatModifierSource Source { get; }
}
