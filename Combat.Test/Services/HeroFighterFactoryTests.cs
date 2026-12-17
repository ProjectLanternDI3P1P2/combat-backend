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
