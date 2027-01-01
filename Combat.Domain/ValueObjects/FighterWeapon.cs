namespace Combat.Domain.ValueObjects;

public sealed record FighterWeapon(Guid ItemId, Guid? ItemInstanceId, string Name, int BaseDamage)
{
    public WeaponCoefficients? Scaling { get; init; }
}

public sealed record WeaponCoefficients(int Strength, int Agility, int Intelligence, bool Magical);

public sealed record AttributePower(int Strength, int Agility, int Intelligence, int Endurance);
