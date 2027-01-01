using Combat.Domain.Enums;

namespace Combat.Domain.ValueObjects;

/// <summary>A buff, debuff or status effect carried by a fighter during a combat.</summary>
public sealed record FighterEffect
{
    public FighterEffect(
        Guid effectId,
        string name,
        FighterEffectKind kind,
        int? remainingTurns = null,
        ItemEffect? itemEffect = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (remainingTurns is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(remainingTurns),
                "Remaining turns cannot be negative."
            );
        }

        EffectId = effectId;
        Name = name;
        Kind = kind;
        RemainingTurns = remainingTurns;
        ItemEffect = itemEffect;
    }

    public int AttackPenaltyPercent { get; init; }
    public int? SourceEffectSeq { get; init; }
    public Guid EffectId { get; }
    public string Name { get; }
    public FighterEffectKind Kind { get; }

    /// <summary>Null for an effect with no intrinsic duration.</summary>
    public int? RemainingTurns { get; init; }
    public ItemEffect? ItemEffect { get; }
}
