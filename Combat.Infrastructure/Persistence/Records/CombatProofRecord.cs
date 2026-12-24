namespace Combat.Infrastructure.Persistence.Records;

/// <summary>One evidence inbox and one immutable completion outbox per combat.</summary>
public sealed class CombatProofRecord
{
    public Guid CombatId { get; set; }
    public Guid? DungeonAcceptanceId { get; set; }
    public Guid? RewardsConfirmationId { get; set; }
    public Guid? ConfirmedAcceptanceId { get; set; }
    public Guid? MessageId { get; set; }
    public byte[]? Payload { get; set; }
    public Guid? EvidenceMessageId { get; set; }
    public byte[]? EvidencePayload { get; set; }
    public DateTimeOffset? EvidencePublishedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
}
