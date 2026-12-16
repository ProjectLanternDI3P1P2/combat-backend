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
