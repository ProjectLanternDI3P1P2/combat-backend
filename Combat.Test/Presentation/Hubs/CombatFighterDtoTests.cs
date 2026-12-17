using Combat.Application.Features.CombatUseCase;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using Combat.Presentation.Hubs;
using FluentAssertions;

namespace Combat.Test.Presentation.Hubs;

public sealed class CombatFighterDtoTests
{
    [Fact]
    public void From_FighterWithEffects_SendsTheirKindAndRemainingTurns()
    {
        var buff = new FighterEffect(Guid.NewGuid(), "Vial of Rage", FighterEffectKind.Buff, 3);
        var debuff = new FighterEffect(Guid.NewGuid(), "Curse", FighterEffectKind.Debuff);

        CombatFighterDto dto = CombatFighterDto.From(CombatFighterView.From(Hero(buff, debuff)));

        dto.Effects.Should()
            .Equal(
                new CombatEffectDto(buff.EffectId, "Vial of Rage", "Buff", 3),
                new CombatEffectDto(debuff.EffectId, "Curse", "Debuff", null)
            );
    }

    [Fact]
    public void From_FighterWithoutEffect_SendsAnEmptyList() =>
        CombatFighterDto.From(CombatFighterView.From(Hero())).Effects.Should().BeEmpty();

    [Fact]
    public void From_EquippedHero_SendsTheBaseStatsAndTheBonusesNextToTheEffectiveStats()
    {
        var state = new FighterInitialState(60, 60, 10, 10, new FighterStats(45, 5, 4), [], [])
        {
            BaseStats = new FighterStats(18, 5, 6),
            StatModifiers =
            [
                new StatModifier(FighterStat.Attack, false, 23, StatModifierSource.Weapon),
                new StatModifier(FighterStat.Attack, true, 10, StatModifierSource.Weapon),
                new StatModifier(FighterStat.Speed, false, -2, StatModifierSource.Equipment),
            ],
        };
        Fighter hero = Fighter.CreateHero(Guid.NewGuid(), "Aldric", 1, state, false);

        CombatFighterDto dto = CombatFighterDto.From(CombatFighterView.From(hero));

        (dto.Attack, dto.Defense, dto.Speed).Should().Be((45, 5, 4));
        dto.BaseStats.Should().Be(new CombatStatsDto(18, 5, 6));
        dto.Bonuses.Should()
            .Equal(
                new CombatBonusDto("Weapon", "Attack", "Flat", 23),
                new CombatBonusDto("Weapon", "Attack", "Percent", 10),
                new CombatBonusDto("Equipment", "Speed", "Flat", -2)
            );
    }

    [Fact]
    public void From_HeroWithALook_SendsItsCodes() =>
        CombatVisualDto
            .From(FighterVisual.Hero("warrior", 2, "dap1", 5, "male"))
            .Appearance.Should()
            .Be(new CombatAppearanceDto(2, "dap1", 5, "male"));

    [Fact]
    public void From_FighterWithoutBonus_SendsItsStatsAsBaseStats()
    {
        CombatFighterDto dto = CombatFighterDto.From(CombatFighterView.From(Hero()));

        dto.BaseStats.Should().Be(new CombatStatsDto(10, 5, 8));
        dto.Bonuses.Should().BeEmpty();
    }

    private static Fighter Hero(params FighterEffect[] effects) =>
        Fighter.CreateHero(
            Guid.NewGuid(),
            "Aldric",
            1,
            new FighterInitialState(60, 60, 10, 10, new FighterStats(10, 5, 8), [], [])
            {
                Effects = effects,
            },
            isFromMockedData: false
        );
}
