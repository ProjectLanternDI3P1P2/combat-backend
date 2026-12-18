namespace Combat.Application.Models;

public sealed class MonsterGenerationOptions
{
    public const string SectionName = "MonsterGeneration";

    public int MaxFloor { get; init; } = 40;

    /// <summary>Percent of each base stat added per floor above the first.</summary>
    public int FloorStatPercent { get; init; } = 7;

    /// <summary>Percent of each stat added per NG+ (dungeon level above the first).</summary>
    public int NewGamePlusStatPercent { get; init; } = 20;

    public int AdditionalPlayerStatMultiplier { get; init; } = 1;

    /// <summary>Maximum number of monsters a single encounter can require.</summary>
    public int MaxMonstersPerEncounter { get; init; } = 10;
}
