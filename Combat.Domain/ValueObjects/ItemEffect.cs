namespace Combat.Domain.ValueObjects;

public enum ItemEffectKind
{
    Unsupported,
    RestoreHp,
    RestoreMana,
    RegenHp,
    BuffAttack,
    BuffDefense,
}

public sealed record ItemEffect(ItemEffectKind Kind, bool Percent, double Value, int Turns)
{
    public bool IsSupported =>
        double.IsFinite(Value)
        && Value > 0
        && (
            Kind switch
            {
                ItemEffectKind.RestoreHp or ItemEffectKind.RestoreMana => Turns == 0,
                ItemEffectKind.RegenHp or ItemEffectKind.BuffAttack or ItemEffectKind.BuffDefense =>
                    Turns > 0 && Turns < int.MaxValue,
                _ => false,
            }
        );

    public int Amount(int basis) =>
        (int)Math.Clamp(Math.Round(Percent ? basis * Value / 100 : Value), 0, int.MaxValue);
}
