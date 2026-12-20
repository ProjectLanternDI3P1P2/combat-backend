using Combat.Domain.Enums;

namespace Combat.Domain.ValueObjects;

/// <summary>The persisted state a fighter is rebuilt from.</summary>
public sealed record FighterSnapshot
{
    public required Guid FighterId { get; init; }
    public required FighterType Type { get; init; }
    public required Guid ExternalId { get; init; }
    public required string Name { get; init; }
    public required int Level { get; init; }
    public required FighterInitialState InitialState { get; init; }
    public required bool IsFromMockedData { get; init; }
    public required int CurrentHp { get; init; }
    public required int CurrentMana { get; init; }
    public required FighterStats CurrentStats { get; init; }
    public required FighterState State { get; init; }
    public IEnumerable<FighterEffect>? Effects { get; init; }
    public FighterVisual? Visual { get; init; }
    public bool IsDefending { get; init; }
    public Guid? OwnerPlayerId { get; init; }
    public int ConsecutiveTimeouts { get; init; }
    public IEnumerable<FighterItem>? Items { get; init; }
}
