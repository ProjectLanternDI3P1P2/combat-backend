using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using FluentAssertions;

namespace Combat.Test.Domain.ValueObjects;

public sealed class FighterInitialStateTests
{
    private static readonly FighterStats Stats = new(10, 5, 8);

    [Fact]
    public void BaseStats_NotGiven_AreTheStats()
    {
        FighterInitialState state = new(10, 10, 0, 0, Stats, [], []);

        state.BaseStats.Should().Be(Stats);
        state.StatModifiers.Should().BeEmpty();
    }

    [Fact]
    public void StatModifiers_SourceListChangedAfterwards_AreNotAffected()
    {
        var modifier = new StatModifier(FighterStat.Attack, false, 3, StatModifierSource.Weapon);
        List<StatModifier> source = [modifier];
        FighterInitialState state = new(10, 10, 0, 0, Stats, [], []) { StatModifiers = source };

        source.Clear();

        state.StatModifiers.Should().Equal(modifier);
    }
}
