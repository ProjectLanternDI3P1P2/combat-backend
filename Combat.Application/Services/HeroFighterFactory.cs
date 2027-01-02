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
        List<StatModifier> modifiers = ModifiersOf(data.Inventory);
        int Stat(FighterStat stat, int basis = 0) =>
            EffectiveStatsCalculator.Apply(basis, stat, modifiers);
        var natural = hero.Power;
        var power = natural is null
            ? null
            : new AttributePower(
                Stat(FighterStat.Strength, natural.Strength),
                Stat(FighterStat.Agility, natural.Agility),
                Stat(FighterStat.Intelligence, natural.Intelligence),
                Stat(FighterStat.Endurance, natural.Endurance)
            );
        var weapon = data.Inventory.ActiveWeapon;
        var scale = weapon?.Scaling;
        bool magical = scale?.Magical == true;
        bool caster = power is not null && hero.ClassCode is "mage" or "shaman";
        int attack = hero.Stats.Attack;
        if (power is not null && scale is not null)
        {
            attack = (int)
                Math.Round(
                    (
                        power.Strength * scale.Strength
                        + power.Agility * scale.Agility
                        + power.Intelligence * scale.Intelligence
                    ) / 100m,
                    MidpointRounding.AwayFromZero
                );
        }
        // Physical weapon damage never enters a spell. A catalyst contributes exactly once.
        int magicBase = magical ? attack : power?.Intelligence ?? 0;
        var traits = CombatTraits.Calculate(modifiers, power, caster, magical, magicBase);
        int extraEndurance = Stat(FighterStat.Endurance);
        int extraIntelligence = Stat(FighterStat.Intelligence);
        int maxHp = Math.Max(1, Stat(FighterStat.MaxHp, hero.MaxHp + extraEndurance * 6));
        int maxMana = Stat(FighterStat.MaxMana, hero.MaxMana + extraIntelligence * 3);
        // Missing run gauges mean first entry. Changing gear may clamp, never refill a carried gauge.
        int hp = currentHp ?? (hero.CurrentHp == hero.MaxHp ? maxHp : hero.CurrentHp);
        int mana = currentMana ?? (hero.CurrentMana == hero.MaxMana ? maxMana : hero.CurrentMana);
        if (hp <= 0 || mana < 0 || (natural is null && (hp > maxHp || mana > maxMana)))
            throw new InvalidHeroCombatDataException(
                hero.HeroId,
                ["The run state of the hero is out of range."]
            );

        var baseStats = new FighterStats(attack, hero.Stats.Defense, hero.Stats.Speed);
        var effective = EffectiveStatsCalculator.Calculate(baseStats, modifiers);
        var initialState = new FighterInitialState(
            Math.Min(hp, maxHp),
            maxHp,
            Math.Min(mana, maxMana),
            maxMana,
            new FighterStats(
                magical ? traits.MagicPower : effective.Attack,
                effective.Defense,
                Stat(FighterStat.Speed, hero.Stats.Speed + Stat(FighterStat.Agility))
            ),
            hero.Abilities.Select(ability => new FighterAbility(
                ability.Code,
                ability.Name,
                traits.ManaCost(ability.ManaCost),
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
            Traits = traits with
            {
                Gear =
                    data.Inventory.Powers.Count == 0
                        ? null
                        : new PowerState
                        {
                            Endurance = power?.Endurance ?? 0,
                            StrengthScale = magical ? 0 : scale?.Strength ?? 100,
                            Powers = data.Inventory.Powers.DistinctBy(p => p.Code).ToArray(),
                        },
            },
            CriticalChance = Math.Min(
                75,
                Stat(FighterStat.CritChance, FighterInitialState.DefaultCriticalChance)
            ),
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

    /// <summary>The base damage of the weapon is added once to its own damage type.</summary>
    private static List<StatModifier> ModifiersOf(CombatInventorySnapshot inventory)
    {
        List<StatModifier> modifiers = [];
        if (inventory.ActiveWeapon is { BaseDamage: > 0 } weapon)
        {
            modifiers.Add(
                new StatModifier(
                    weapon.Scaling?.Magical == true ? FighterStat.MagicPower : FighterStat.Attack,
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
