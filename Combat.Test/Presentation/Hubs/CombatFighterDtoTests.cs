using System.Text.Json;
using Combat.Application.Features.CombatUseCase;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using Combat.Presentation.Hubs;
using FluentAssertions;
using Moq;

namespace Combat.Test.Presentation.Hubs;

public sealed class CombatFighterDtoTests
{
    [Fact]
    public void From_FighterWithEffects_SendsTheirKindAndRemainingTurns()
    {
        var buff = new FighterEffect(Guid.NewGuid(), "Vial of Rage", FighterEffectKind.Buff, 3);
        var debuff = new FighterEffect(Guid.NewGuid(), "Curse", FighterEffectKind.Debuff);

        CombatFighterDto dto = CombatFighterDto.From(
            CombatFighterView.From(Hero(buff, debuff), null, null)
        );

        dto.Effects.Should()
            .Equal(
                new CombatEffectDto(buff.EffectId, "Vial of Rage", "Buff", 3),
                new CombatEffectDto(debuff.EffectId, "Curse", "Debuff", null)
            );
    }

    [Fact]
    public void From_FighterWithoutEffect_SendsAnEmptyList() =>
        CombatFighterDto
            .From(CombatFighterView.From(Hero(), null, null))
            .Effects.Should()
            .BeEmpty();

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

        CombatFighterDto dto = CombatFighterDto.From(CombatFighterView.From(hero, null, null));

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
    public void From_HeroWithALook_SendsItsCodesAndEquipment()
    {
        var item = new FighterEquipmentItem("SHIELD", "Ward", "EPIC");
        var visual = FighterVisual.Hero("warrior", 2, "dap1", 5, "male") with
        {
            Equipment = [item],
        };

        var response = CombatVisualDto.From(visual);

        response.Appearance.Should().Be(new CombatAppearanceDto(2, "dap1", 5, "male"));
        response.Equipment.Should().Equal(item);
    }

    [Fact]
    public void From_FighterWithoutBonus_SendsItsStatsAsBaseStats()
    {
        CombatFighterDto dto = CombatFighterDto.From(CombatFighterView.From(Hero(), null, null));

        dto.BaseStats.Should().Be(new CombatStatsDto(10, 5, 8));
        dto.Bonuses.Should().BeEmpty();
    }

    [Fact]
    public void From_CombatOnAHeroTurn_SendsTheChancesOfEachFighter()
    {
        Fighter hero = Hero();
        Fighter monster = Fighter.CreateMonster(
            Guid.NewGuid(),
            "Moss Wolf",
            1,
            new FighterInitialState(20, 20, 0, 0, new FighterStats(4, 2, 7), [], [])
            {
                CriticalChance = 15,
            }
        );
        CombatInstance combat = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Enemy,
            [hero, monster],
            DateTimeOffset.UnixEpoch
        );
        combat.Start(Mock.Of<IDice>(), DateTimeOffset.UnixEpoch, 30);

        JsonElement fighters = JsonSerializer
            .SerializeToElement(
                CombatSnapshotDto.From(CombatView.From(combat)),
                JsonSerializerOptions.Web
            )
            .GetProperty("fighters");

        fighters[0].GetProperty("criticalChance").GetInt32().Should().Be(10);
        fighters[0].GetProperty("dodgeChance").ValueKind.Should().Be(JsonValueKind.Null);
        fighters[1].GetProperty("criticalChance").GetInt32().Should().Be(15);
        fighters[1].GetProperty("dodgeChance").GetInt32().Should().Be(4);
        fighters[0].GetProperty("heroDodgeChance").ValueKind.Should().Be(JsonValueKind.Null);
        fighters[1].GetProperty("heroDodgeChance").GetInt32().Should().Be(6);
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
