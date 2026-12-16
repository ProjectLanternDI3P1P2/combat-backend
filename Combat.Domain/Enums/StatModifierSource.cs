namespace Combat.Domain.Enums;

/// <summary>Where a modifier comes from, so that a client can explain a stat to the player.</summary>
public enum StatModifierSource
{
    /// <summary>The active weapon: its base damage and its own modifiers.</summary>
    Weapon,

    /// <summary>Any other equipped item.</summary>
    Equipment,
}
