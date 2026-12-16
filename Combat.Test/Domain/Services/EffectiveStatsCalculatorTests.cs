using Combat.Domain.Enums;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using FluentAssertions;

namespace Combat.Test.Domain.Services;

public sealed class EffectiveStatsCalculatorTests
{
    private static readonly FighterStats BaseStats = new(18, 12, 6);

    [Fact]
    public void Calculate_NoModifier_ReturnsTheBaseStats() =>
        EffectiveStatsCalculator.Calculate(BaseStats, []).Should().Be(BaseStats);

    [Fact]
    public void Calculate_FlatAndPercent_AddsTheFlatBonusesBeforeThePercentages()
    {
        // (18 + 20 + 3) x 1.10 = 45.1
        FighterStats stats = EffectiveStatsCalculator.Calculate(
            BaseStats,
            [
                Percent(FighterStat.Attack, 10),
                Flat(FighterStat.Attack, 20),
                Flat(FighterStat.Attack, 3),
            ]
        );

        stats.Should().Be(new FighterStats(45, 12, 6));
    }

    [Fact]
    public void Calculate_SeveralPercentages_AreSummedNotCompounded()
    {
        // 100 x (1 + 0.50 + 0.50) = 200, not 225
        FighterStats stats = EffectiveStatsCalculator.Calculate(
            new FighterStats(100, 0, 0),
            [Percent(FighterStat.Attack, 50), Percent(FighterStat.Attack, 50)]
        );

        stats.Attack.Should().Be(200);
    }

    [Fact]
    public void Calculate_EachModifier_ChangesOnlyItsOwnStat()
    {
        FighterStats stats = EffectiveStatsCalculator.Calculate(
            BaseStats,
            [Flat(FighterStat.Attack, 1), Flat(FighterStat.Defense, 2), Flat(FighterStat.Speed, 3)]
        );

        stats.Should().Be(new FighterStats(19, 14, 9));
    }

    [Theory]
    [InlineData(false, -5, 7)]
    [InlineData(true, -50, 6)]
    [InlineData(false, -100, 0)]
    [InlineData(true, -300, 0)]
    public void Calculate_NegativeValue_IsADebuffThatStopsAtZero(
        bool percent,
        double value,
        int expectedDefense
    )
    {
        FighterStats stats = EffectiveStatsCalculator.Calculate(
            BaseStats,
            [new StatModifier(FighterStat.Defense, percent, value, StatModifierSource.Equipment)]
        );

        stats.Defense.Should().Be(expectedDefense);
    }

    [Fact]
    public void Calculate_FlatAndPercentBothNegative_StaysAtZero()
    {
        // (12 - 20) x (1 - 2) would be +8 if the total were not bounded before the percentages.
        FighterStats stats = EffectiveStatsCalculator.Calculate(
            BaseStats,
            [Flat(FighterStat.Defense, -20), Percent(FighterStat.Defense, -200)]
        );

        stats.Defense.Should().Be(0);
    }

    [Fact]
    public void Calculate_HalfPoint_IsRoundedUp()
    {
        // 25 x 1.10 = 27.5 and 5 x 1.10 = 5.5 and 45 x 1.10 = 49.5
        FighterStats stats = EffectiveStatsCalculator.Calculate(
            new FighterStats(25, 5, 45),
            [
                Percent(FighterStat.Attack, 10),
                Percent(FighterStat.Defense, 10),
                Percent(FighterStat.Speed, 10),
            ]
        );

        stats.Should().Be(new FighterStats(28, 6, 50));
    }

    [Fact]
    public void Calculate_HugeBonus_StopsAtTheLargestInteger() =>
        EffectiveStatsCalculator
            .Calculate(BaseStats, [Flat(FighterStat.Attack, double.MaxValue)])
            .Attack.Should()
            .Be(int.MaxValue);

    private static StatModifier Flat(FighterStat stat, double value) =>
        new(stat, false, value, StatModifierSource.Weapon);

    private static StatModifier Percent(FighterStat stat, double value) =>
        new(stat, true, value, StatModifierSource.Weapon);
}
