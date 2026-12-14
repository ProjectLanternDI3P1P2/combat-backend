using Combat.Infrastructure.ExternalServices.Rewards;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Moq;
using Reward.Contracts.V1;

namespace Combat.Test.ExternalServices.Rewards;

public class RewardsInventoryClientTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadsRunInventoryAndPreservesRawDamageAndStackIdentity(bool equipped)
    {
        Guid hero = Guid.NewGuid(),
            run = Guid.NewGuid(),
            stack = Guid.NewGuid();
        var reply = new CombatInventorySnapshot
        {
            HeroId = hero.ToString(),
            RunId = run.ToString(),
        };
        if (equipped)
        {
            reply.ActiveWeapon = new CombatWeapon
            {
                ItemId = Guid.NewGuid().ToString(),
                Name = "Sword",
                BaseDamage = 20,
            };
            reply.ActiveWeapon.Modifiers.Add(new WeaponModifier { Value = 10 });
            reply.Consumables.Add(
                new CombatConsumable
                {
                    ItemId = Guid.NewGuid().ToString(),
                    RunItemId = stack.ToString(),
                    Name = "Potion",
                    Category = "POTION",
                    Quantity = 2,
                    Effects =
                    {
                        new ConsumableEffect
                        {
                            EffectCode = ConsumableEffectCode.ConsumableEffectRestoreMana,
                            ValueType = ModifierType.Percent,
                            Value = 25,
                        },
                    },
                }
            );
        }
        var rpc = new Mock<RewardCombatService.RewardCombatServiceClient>();
        rpc.Setup(c =>
                c.GetCombatInventorySnapshotAsync(
                    It.Is<GetCombatInventorySnapshotRequest>(r =>
                        r.HeroId == hero.ToString() && r.RunId == run.ToString()
                    ),
                    null,
                    It.IsAny<DateTime?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(
                new AsyncUnaryCall<CombatInventorySnapshot>(
                    Task.FromResult(reply),
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => new Metadata(),
                    () => { }
                )
            );
        var client = new RewardsInventoryClient(rpc.Object, new ConfigurationBuilder().Build());

        var inventory = await client.GetCombatInventorySnapshotAsync(
            hero,
            run,
            TestContext.Current.CancellationToken
        );

        if (equipped)
        {
            inventory.ActiveWeapon!.BaseDamage.Should().Be(20);
            var item = inventory.Items.Should().ContainSingle().Subject;
            item.ItemId.Should().Be(stack);
            item.Quantity.Should().Be(2);
            item.Effects.Should()
                .ContainSingle()
                .Which.Should()
                .Be(
                    new Combat.Domain.ValueObjects.ItemEffect(
                        Combat.Domain.ValueObjects.ItemEffectKind.RestoreMana,
                        true,
                        25,
                        0
                    )
                );
        }
        else
        {
            inventory.ActiveWeapon.Should().BeNull();
            inventory.Items.Should().BeEmpty();
        }
    }
}
