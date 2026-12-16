using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using FluentAssertions;

namespace Combat.Test.Domain.ValueObjects;

public sealed class StatModifierTests
{
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Constructor_ValueThatIsNotANumber_Throws(double value)
    {
        Action act = () =>
            _ = new StatModifier(FighterStat.Attack, false, value, StatModifierSource.Weapon);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
