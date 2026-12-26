using Combat.Application.Exceptions;
using Combat.Application.Models.HeroCombat;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;

namespace Combat.Application.Services;

/// <summary>Maps the hero data retrieved at combat initialization to its temporary combat state.</summary>
public static class HeroFighterFactory
{
    /// <param name="currentHp">
    /// Hit points carried by the run; they replace Player's (full) value when present.
    /// </param>
    /// <param name="currentMana">Mana carried by the run, same rule.</param>
    public static Fighter Create(
        HeroCombatData data,
        int? currentHp = null,
        int? currentMana = null
    )
    {
        ArgumentNullException.ThrowIfNull(data);

        HeroCombatSnapshot hero = data.Hero;
        int hp = currentHp ?? hero.CurrentHp;
        int mana = currentMana ?? hero.CurrentMana;
        if (hp <= 0 || hp > hero.MaxHp || mana < 0 || mana > hero.MaxMana)
        {
            throw new InvalidHeroCombatDataException(
                hero.HeroId,
                [
                    $"The run state of the hero is out of range (hp {hp}/{hero.MaxHp}, mana {mana}/{hero.MaxMana}).",
                ]
            );
        }

        var baseStats = new FighterStats(hero.Stats.Attack, hero.Stats.Defense, hero.Stats.Speed);
        List<StatModifier> modifiers = ModifiersOf(data.Inventory);

        var initialState = new FighterInitialState(
            hp,
            hero.MaxHp,
            mana,
            hero.MaxMana,
            EffectiveStatsCalculator.Calculate(baseStats, modifiers),
            hero.Abilities.Select(ability => new FighterAbility(
                ability.Code,
                ability.Name,
                ability.ManaCost,
                ability.TargetType,
                ability.Power
            )),
            data.Inventory.Items.Select(item => new FighterItem(
                item.ItemId,
                item.Name,
                item.Category,
                item.Quantity,
                item.Effects
            )
            {
                DefinitionId = item.DefinitionId,
            })
        )
        {
            ActiveWeapon = data.Inventory.ActiveWeapon,
            BaseStats = baseStats,
            StatModifiers = modifiers,
        };

        FighterVisual visual = FighterVisual.Hero(
            hero.ClassCode,
            hero.Appearance?.SkinTone,
            hero.Appearance?.HairStyle,
            hero.Appearance?.HairColor,
            hero.Appearance?.Gender
        ) with
        {
            Equipment = data.Inventory.Equipment,
        };

        return Fighter.CreateHero(
            hero.HeroId,
            hero.Name,
            hero.Level,
            initialState,
            data.IsMocked,
            visual
        );
    }

    /// <summary>The base damage of the weapon counts as a flat attack bonus.</summary>
    private static List<StatModifier> ModifiersOf(CombatInventorySnapshot inventory)
    {
        List<StatModifier> modifiers = [];
        if (inventory.ActiveWeapon is { BaseDamage: > 0 } weapon)
        {
            modifiers.Add(
                new StatModifier(
                    FighterStat.Attack,
                    percent: false,
                    weapon.BaseDamage,
                    StatModifierSource.Weapon
                )
            );
        }

        modifiers.AddRange(inventory.StatModifiers);
        return modifiers;
    }
}
