namespace Combat.Domain.ValueObjects;

/// <summary>
/// What a client needs to draw a fighter, as codes only, never an image (Player rule:
/// squads exchange codes). A hero carries the Player class and appearance codes; a
/// monster carries the sprite key of its definition.
/// </summary>
public sealed record FighterVisual(
    string Kind,
    string? ClassCode = null,
    int? SkinTone = null,
    string? HairStyle = null,
    int? HairColor = null,
    string? SpriteKey = null,
    bool IsBoss = false
)
{
    public const string HeroKind = "hero";
    public const string MonsterKind = "monster";

    /// <summary>Player code, "female" or "male"; null for a monster or an older combat.</summary>
    public string? Gender { get; init; }

    public IReadOnlyList<FighterEquipmentItem>? Equipment { get; init; }

    public bool HasAppearance => SkinTone is not null && HairStyle is not null;

    public static FighterVisual Hero(
        string classCode,
        int? skinTone,
        string? hairStyle,
        int? hairColor,
        string? gender = null
    ) => new(HeroKind, classCode, skinTone, hairStyle, hairColor) { Gender = gender };

    public static FighterVisual Monster(string spriteKey, bool isBoss) =>
        new(MonsterKind, SpriteKey: spriteKey, IsBoss: isBoss);
}

public sealed record FighterEquipmentItem(string Type, string Name, string Rarity)
{
    public string VisualKey { get; init; } = string.Empty;
}
