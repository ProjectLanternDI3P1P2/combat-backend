namespace Combat.Domain.ValueObjects;

public sealed record FighterWeapon(Guid ItemId, Guid? ItemInstanceId, string Name, int BaseDamage);
