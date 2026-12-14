using Combat.Application.Models.HeroCombat;
using Combat.Application.Services;
using Combat.Domain.Entities;

namespace Combat.Test.Services;

public sealed class HeroFighterFactoryTests
{
    [Theory]
    [InlineData(null, null, 100, 30)]
    [InlineData(42, 0, 42, 0)]
    [InlineData(null, 0, 100, 0)]
    [InlineData(42, null, 42, 30)]
    public void Create_UsesRunVitalsOrPlayerMaximums(
        int? currentHp,
        int? currentMana,
        int expectedHp,
        int expectedMana
    )
    {
        Guid heroId = Guid.NewGuid();
        var data = new HeroCombatData
        {
            Hero = new HeroCombatSnapshot
            {
                HeroId = heroId,
                Name = "Hero",
                Level = 3,
                CurrentHp = 80,
                MaxHp = 100,
                CurrentMana = 12,
                MaxMana = 30,
                Stats = new HeroCombatStats
                {
                    Attack = 10,
                    Defense = 5,
                    Speed = 7,
                },
                Abilities = [],
            },
            Inventory = new CombatInventorySnapshot { HeroId = heroId, Items = [] },
        };

        Fighter fighter = HeroFighterFactory.Create(data, currentHp, currentMana);

        Assert.Equal(expectedHp, fighter.CurrentHp);
        Assert.Equal(expectedMana, fighter.CurrentMana);
    }
}
