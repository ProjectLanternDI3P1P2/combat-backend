using Combat.Application.Models.HeroCombat;
using Combat.Application.Services;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using FluentAssertions;

namespace Combat.Test.Services;

public sealed class HeroFighterFactoryTests
{
    private static readonly Guid HeroId = Guid.NewGuid();
    private static readonly FighterStats PlayerStats = new(18, 12, 6);

    [Fact]
    public void Create_WeaponAndArmor_EntersTheCombatWithTheEffectiveStats()
    {
        StatModifier[] received =
        [
            new(FighterStat.Attack, false, 3, StatModifierSource.Weapon),
            new(FighterStat.Attack, true, 10, StatModifierSource.Weapon),
            new(FighterStat.Defense, false, 4, StatModifierSource.Equipment),
            new(FighterStat.Speed, false, -2, StatModifierSource.Equipment),
        ];

        Fighter fighter = HeroFighterFactory.Create(Data(Sword(20), received));

        // Attack: (18 + 20 + 3) x 1.10 = 45.1
        fighter.Stats.Should().Be(new FighterStats(45, 16, 4));
        fighter.InitialState.Stats.Should().Be(fighter.Stats);
        fighter.InitialState.BaseStats.Should().Be(PlayerStats);
        fighter
            .InitialState.StatModifiers.Should()
            .Equal([
                new StatModifier(FighterStat.Attack, false, 20, StatModifierSource.Weapon),
                .. received,
            ]);
    }

    [Fact]
    public void Create_NothingEquipped_KeepsTheStatsOfPlayer()
    {
        Fighter fighter = HeroFighterFactory.Create(Data(weapon: null, []));

        fighter.Stats.Should().Be(PlayerStats);
        fighter.InitialState.BaseStats.Should().Be(PlayerStats);
        fighter.InitialState.StatModifiers.Should().BeEmpty();
    }

    [Fact]
    public void Create_WeaponWithoutConfiguredDamage_AddsNoModifier()
    {
        Fighter fighter = HeroFighterFactory.Create(Data(Sword(0), []));

        fighter.Stats.Should().Be(PlayerStats);
        fighter.InitialState.StatModifiers.Should().BeEmpty();
    }

    [Fact]
    public void WeaponAffinity_DoesNotGivePhysicalDamageToSpells()
    {
        var physical = Sword(30) with { Scaling = new(100, 25, 0, false) };
        var wand = Sword(10) with { Scaling = new(0, 0, 100, true) };
        Fighter Create(FighterWeapon item, string heroClass, AttributePower attributes)
        {
            var data = Data(item, []);
            return HeroFighterFactory.Create(
                data with
                {
                    Hero = data.Hero with { ClassCode = heroClass, Power = attributes },
                }
            );
        }
        var mage = new AttributePower(6, 14, 20, 9);
        var warrior = new AttributePower(18, 9, 7, 16);
        var mageSword = Create(physical, "mage", mage);
        var mageWand = Create(wand, "mage", mage);
        mageSword.Traits.MagicPower.Should().Be(20);
        mageWand.Traits.MagicPower.Should().Be(30);
        mageWand.Stats.Attack.Should().Be(30);
        mageSword.Stats.Attack.Should().Be(40);
        Create(physical, "warrior", warrior).Stats.Attack.Should().Be(50);
        Create(wand, "warrior", warrior).Stats.Attack.Should().Be(17);
    }

    [Fact]
    public void Gauges_FillOnlyOnFirstEntry_ClampOnRemovalAndNeverHealOnSwap()
    {
        var data = Data(
            null,
            [
                new(FighterStat.MaxHp, false, 18, StatModifierSource.Equipment),
                new(FighterStat.Endurance, false, 2, StatModifierSource.Equipment),
                new(FighterStat.MaxHp, true, 10, StatModifierSource.Equipment),
                new(FighterStat.Intelligence, false, 3, StatModifierSource.Equipment),
                new(FighterStat.MaxMana, false, 7, StatModifierSource.Equipment),
            ]
        );
        data = data with { Hero = data.Hero with { Power = new(10, 10, 10, 10) } };
        var first = HeroFighterFactory.Create(data);
        (first.CurrentHp, first.CurrentMana).Should().Be((165, 36));
        var wounded = HeroFighterFactory.Create(data, 85, 11);
        (wounded.CurrentHp, wounded.CurrentMana).Should().Be((85, 11));
        var unequipped = HeroFighterFactory.Create(
            data with
            {
                Inventory = Data(null, []).Inventory,
            },
            155,
            35
        );
        (unequipped.CurrentHp, unequipped.CurrentMana).Should().Be((120, 20));
        var again = HeroFighterFactory.Create(data, unequipped.CurrentHp, unequipped.CurrentMana);
        (again.CurrentHp, again.CurrentMana).Should().Be((120, 20));
    }

    [Fact]
    public void StackingBonuses_RespectsAllChanceAndMitigationCaps()
    {
        var data = Data(
            null,
            Enum.GetValues<FighterStat>()
                .Select(s => new StatModifier(s, false, 500, StatModifierSource.Equipment))
                .ToArray()
        );
        var fighter = HeroFighterFactory.Create(data);
        var traits = fighter.Traits;
        (fighter.CriticalChance, traits.CritDamage, traits.BlockChance, traits.BlockPower)
            .Should()
            .Be((75, 250, 65, 75));
        (traits.Dodge, traits.LifeSteal, traits.ManaCostReduction).Should().Be((35, 20, 40));
        traits.ManaCost(1).Should().Be(1);
        traits.ManaCost(10).Should().Be(6);
        traits.StatusResistance.Should().Be(60);
        traits.BuffDuration(5).Should().Be(10);
    }

    private static FighterWeapon Sword(int baseDamage) =>
        new(Guid.NewGuid(), null, "Sword", baseDamage);

    [Fact]
    public void Create_HeroWithALook_PassesItsCodesOn()
    {
        HeroCombatData data = Data(weapon: null, []);

        Fighter fighter = HeroFighterFactory.Create(
            data with
            {
                Hero = data.Hero with
                {
                    ClassCode = "mage",
                    Appearance = new HeroAppearanceSnapshot(2, "dap1", 5, "male"),
                },
            }
        );

        fighter.Visual.Should().Be(FighterVisual.Hero("mage", 2, "dap1", 5, "male"));
    }

    private static HeroCombatData Data(
        FighterWeapon? weapon,
        IReadOnlyList<StatModifier> modifiers
    ) =>
        new()
        {
            Hero = new HeroCombatSnapshot
            {
                HeroId = HeroId,
                Name = "Aldric",
                Level = 3,
                CurrentHp = 120,
                MaxHp = 120,
                CurrentMana = 20,
                MaxMana = 20,
                Stats = new HeroCombatStats
                {
                    Attack = PlayerStats.Attack,
                    Defense = PlayerStats.Defense,
                    Speed = PlayerStats.Speed,
                },
                Abilities = [],
            },
            Inventory = new CombatInventorySnapshot
            {
                HeroId = HeroId,
                Items = [],
                ActiveWeapon = weapon,
                StatModifiers = modifiers,
            },
        };
}
