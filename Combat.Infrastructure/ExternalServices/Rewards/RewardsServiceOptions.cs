namespace Combat.Infrastructure.ExternalServices.Rewards;

public sealed class RewardsServiceOptions
{
    public const string SectionName = "ExternalServices:Rewards";

    /// <summary>Serve mocked inventories only when the real Rewards service is unavailable.</summary>
    public bool IsMockFallbackEnabled { get; init; }

    /// <summary>Rewards loot table drawn for a defeated monster (seeded by Rewards).</summary>
    public Guid MonsterLootTableId { get; init; } = Guid.Parse("cb000000-0000-4000-8000-000000000031");

    /// <summary>Rewards loot table drawn for a defeated boss (seeded by Rewards).</summary>
    public Guid BossLootTableId { get; init; } = Guid.Parse("cb000000-0000-4000-8000-000000000032");
}
