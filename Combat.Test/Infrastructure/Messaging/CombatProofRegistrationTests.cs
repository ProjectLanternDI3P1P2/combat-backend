using Combat.Infrastructure.Messaging;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Combat.Test.Infrastructure.Messaging;

public sealed class CombatProofRegistrationTests
{
    [Theory]
    [InlineData("", "reward")]
    [InlineData("dungeon", "")]
    [InlineData("same", "same")]
    public void ProofDeliveryRejectsMissingOrSharedQueues(string dungeon, string reward)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RabbitMq:ConsumeCombatProofs"] = "true",
                    ["RabbitMq:DungeonAcceptanceQueueName"] = dungeon,
                    ["RabbitMq:RewardConfirmationQueueName"] = reward,
                }
            )
            .Build();

        var register = () => new ServiceCollection().AddMessaging(config);
        register.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProofDeliveryIsIndependentOfTheGenericPublisher(bool consume)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RabbitMq:ConsumeCombatProofs"] = consume.ToString(),
                    ["RabbitMq:Enabled"] = (!consume).ToString(),
                }
            )
            .Build();
        var services = new ServiceCollection().AddMessaging(config);
        services.Any(s => s.ServiceType == typeof(CombatProofInbox)).Should().Be(consume);
        services.Any(s => s.ImplementationType == typeof(CombatProofWorker)).Should().Be(consume);
    }
}
