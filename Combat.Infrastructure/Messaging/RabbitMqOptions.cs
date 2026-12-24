namespace Combat.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public bool PublishBestiary { get; init; }
    public int EvidenceBatchBytes { get; init; } = CombatEvidence.TargetBytes;
    public bool PublishEvidence { get; init; }
    public bool ConsumeCombatProofs { get; init; }
    public string DungeonAcceptanceQueueName { get; init; } = "combat.dungeon-acceptance";
    public string RewardConfirmationQueueName { get; init; } = "combat.reward-confirmation";
    public bool Enabled { get; init; }
    public string HostName { get; init; } = "localhost";
    public int Port { get; init; } = 5672;
    public string VirtualHost { get; init; } = "/";
    public string UserName { get; init; } = "guest";
    public string Password { get; init; } = "guest";
    public string ExchangeName { get; init; } = "combat.events";
}
