using Combat.Domain.Enums;
using Combat.Domain.Services;

namespace Combat.Domain.ValueObjects;

/// <summary>Frozen secondary stats. Defaults also resume fights saved before equipment V1.</summary>
public sealed record CombatTraits
{
    public PowerState? Gear { get; init; }
    public int MagicPower { get; init; }
    public bool MagicalWeapon { get; init; }
    public bool SpellCaster { get; init; }
    public int CritDamage { get; init; } = 150;
    public int Penetration { get; init; }
    public int LifeSteal { get; init; }
    public int Accuracy { get; init; }
    public int Execution { get; init; }
    public int MagicResistance { get; init; }
    public int BlockChance { get; init; }
    public int BlockPower { get; init; }
    public int Dodge { get; init; }
    public int HpRegen { get; init; }
    public int ManaRegen { get; init; }
    public int Thorns { get; init; }
    public int HealingPower { get; init; }
    public int HealingReceived { get; init; }
    public int Initiative { get; init; }
    public int StatusResistance { get; init; }
    public int EffectDuration { get; init; }
    public int ManaCostReduction { get; init; }

    public int ManaCost(int cost) =>
        cost == 0
            ? 0
            : Math.Max(
                1,
                (int)
                    Math.Round(
                        cost * (100 - ManaCostReduction) / 100m,
                        MidpointRounding.AwayFromZero
                    )
            );

    public int BuffDuration(int turns) =>
        (int)
            Math.Clamp(
                Math.Round(
                    (decimal)turns * (100 + EffectDuration) / 100,
                    MidpointRounding.AwayFromZero
                ),
                1,
                int.MaxValue - 1
            );

    public static CombatTraits Calculate(
        IReadOnlyCollection<StatModifier> modifiers,
        AttributePower? power,
        bool caster,
        bool magical,
        int magicBase
    )
    {
        int Stat(FighterStat stat, int cap, int basis = 0) =>
            Math.Min(cap, EffectiveStatsCalculator.Apply(basis, stat, modifiers));
        int block = Stat(FighterStat.BlockChance, 65);
        return new()
        {
            MagicalWeapon = magical,
            SpellCaster = caster,
            MagicPower = Stat(FighterStat.MagicPower, int.MaxValue, magicBase),
            CritDamage = Stat(FighterStat.CritDamage, 250, 150),
            Penetration = Stat(FighterStat.Penetration, 35, (power?.Strength ?? 0) / 10),
            LifeSteal = Stat(FighterStat.LifeSteal, 20),
            Accuracy = Stat(FighterStat.Accuracy, 30),
            Execution = Stat(FighterStat.Execution, 50),
            MagicResistance = Stat(FighterStat.MagicResistance, 100),
            BlockChance = block,
            BlockPower =
                block == 0 ? 0 : Stat(FighterStat.BlockPower, 75, 35 + (power?.Endurance ?? 0) / 3),
            Dodge = Stat(FighterStat.Dodge, 35),
            HpRegen = Stat(FighterStat.HpRegen, 10),
            ManaRegen = Stat(FighterStat.ManaRegen, 3),
            Thorns = Stat(FighterStat.Thorns, 30),
            HealingPower = Stat(FighterStat.HealingPower, 75, (power?.Intelligence ?? 0) / 2),
            HealingReceived = Stat(FighterStat.HealingReceived, 50),
            Initiative = Stat(FighterStat.Initiative, 50),
            StatusResistance = Stat(FighterStat.StatusResistance, 60),
            EffectDuration = Stat(FighterStat.EffectDuration, 100),
            ManaCostReduction = Stat(FighterStat.ManaCostReduction, 40),
        };
    }
}
