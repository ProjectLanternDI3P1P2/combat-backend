using Combat.Application.Exceptions;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using Combat.Infrastructure.ExternalServices.Rewards;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Moq;
using Reward.Contracts.V1;
using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;

namespace Combat.Test.ExternalServices.Rewards;

public class RewardsInventoryClientTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Consume_ReturnsRewardsQuantityAndSendsCommandAsIdempotencyKey(bool legacy)
    {
        Guid hero = Guid.NewGuid(),
            run = Guid.NewGuid(),
            stack = Guid.NewGuid(),
            combat = Guid.NewGuid(),
            player = Guid.NewGuid(),
            command = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var appliedAt = legacy
            ? null
            : Timestamp.FromDateTimeOffset(DateTimeOffset.FromUnixTimeSeconds(1770000000));
        var rpc = new Mock<RewardCombatService.RewardCombatServiceClient>(MockBehavior.Strict);
        rpc.Setup(c =>
                c.ConsumeCombatConsumableAsync(
                    It.Is<ConsumeCombatConsumableRequest>(request =>
                        request.HeroId == hero.ToString()
                        && request.RunId == run.ToString()
                        && request.RunItemId == stack.ToString()
                        && request.IdempotencyKey == command.ToString()
                        && request.UseId == command.ToString()
                        && request.ActionId == command.ToString()
                        && request.CombatId == combat.ToString()
                        && request.PlayerId == player.ToString()
                    ),
                    null,
                    It.IsAny<DateTime?>(),
                    token
                )
            )
            .Returns(
                ConsumeReply(
                    Task.FromResult(
                        new ConsumeCombatConsumableReply
                        {
                            RemainingQuantity = 4,
                            AppliedAt = appliedAt,
                        }
                    )
                )
            );
        var client = new RewardsInventoryClient(rpc.Object, new ConfigurationBuilder().Build());

        var debit = await client.ConsumeAsync(hero, run, stack, command, combat, player, token);

        debit.RemainingQuantity.Should().Be(4);
        debit.AppliedAt.Should().Be(appliedAt?.ToDateTimeOffset());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Consume_RejectsAReceiptForADifferentUseOrStack(bool differentUse)
    {
        Guid stack = Guid.NewGuid(),
            command = Guid.NewGuid();
        var rpc = new Mock<RewardCombatService.RewardCombatServiceClient>();
        rpc.Setup(c =>
                c.ConsumeCombatConsumableAsync(
                    It.IsAny<ConsumeCombatConsumableRequest>(),
                    null,
                    It.IsAny<DateTime?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(
                ConsumeReply(
                    Task.FromResult(
                        new ConsumeCombatConsumableReply
                        {
                            UseId = (differentUse ? Guid.NewGuid() : command).ToString(),
                            RunItemId = (differentUse ? stack : Guid.NewGuid()).ToString(),
                        }
                    )
                )
            );
        var client = new RewardsInventoryClient(rpc.Object, new ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<InvalidHeroCombatDataException>(() =>
            client.ConsumeAsync(
                Guid.NewGuid(),
                Guid.NewGuid(),
                stack,
                command,
                Guid.NewGuid(),
                Guid.NewGuid(),
                TestContext.Current.CancellationToken
            )
        );
    }

    [Theory]
    [InlineData(StatusCode.Unavailable, typeof(ExternalServiceUnavailableException))]
    [InlineData(StatusCode.DeadlineExceeded, typeof(ExternalServiceUnavailableException))]
    [InlineData(StatusCode.NotFound, typeof(ConsumableRejectedException))]
    [InlineData(StatusCode.FailedPrecondition, typeof(ConsumableRejectedException))]
    [InlineData(StatusCode.AlreadyExists, typeof(ConsumableRejectedException))]
    [InlineData(StatusCode.Cancelled, typeof(RpcException))]
    public async Task Consume_ClassifiesRewardsFailures(StatusCode code, Type expectedType)
    {
        var failure = new RpcException(new Status(code, "Rewards response"));
        var rpc = new Mock<RewardCombatService.RewardCombatServiceClient>();
        rpc.Setup(c =>
                c.ConsumeCombatConsumableAsync(
                    It.IsAny<ConsumeCombatConsumableRequest>(),
                    null,
                    It.IsAny<DateTime?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(ConsumeReply(Task.FromException<ConsumeCombatConsumableReply>(failure)));
        var client = new RewardsInventoryClient(rpc.Object, new ConfigurationBuilder().Build());

        var exception = await Record.ExceptionAsync(() =>
            client.ConsumeAsync(
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                TestContext.Current.CancellationToken
            )
        );

        exception.Should().BeOfType(expectedType);
        if (code == StatusCode.Cancelled)
            exception.Should().BeSameAs(failure);
        else
            exception!.InnerException.Should().BeSameAs(failure);
    }

    [Fact]
    public async Task GetCombatInventorySnapshot_ReadsTheModifiersOfTheWeaponAndTheOtherItems()
    {
        var reply = new CombatInventorySnapshot
        {
            ActiveWeapon = new CombatWeapon
            {
                ItemId = Guid.NewGuid().ToString(),
                Name = "Sword",
                BaseDamage = 20,
                Modifiers =
                {
                    Modifier(ModifierStat.Attack, ModifierType.Flat, 3),
                    Modifier(ModifierStat.Attack, ModifierType.Percent, 10),
                },
            },
            SetModifiers = { Modifier(ModifierStat.MaxMana, ModifierType.Percent, 10) },
            EquipmentModifiers =
            {
                Equipped(Modifier(ModifierStat.Defense, ModifierType.Flat, 4)),
                Equipped(Modifier(ModifierStat.Speed, ModifierType.Flat, -2)),
            },
        };

        IReadOnlyList<StatModifier> modifiers = await ReadModifiersAsync(reply);

        modifiers
            .Should()
            .Equal(
                new StatModifier(FighterStat.Attack, false, 3, StatModifierSource.Weapon),
                new StatModifier(FighterStat.Attack, true, 10, StatModifierSource.Weapon),
                new StatModifier(FighterStat.Defense, false, 4, StatModifierSource.Equipment),
                new StatModifier(FighterStat.Speed, false, -2, StatModifierSource.Equipment),
                new StatModifier(FighterStat.MaxMana, true, 10, StatModifierSource.Equipment)
            );
    }

    [Fact]
    public async Task GetCombatInventorySnapshot_ArmorWithoutWeapon_KeepsTheArmorModifiers()
    {
        var reply = new CombatInventorySnapshot
        {
            EquipmentModifiers = { Equipped(Modifier(ModifierStat.Defense, ModifierType.Flat, 4)) },
        };

        IReadOnlyList<StatModifier> modifiers = await ReadModifiersAsync(reply);

        modifiers.Should().ContainSingle().Which.Stat.Should().Be(FighterStat.Defense);
    }

    [Fact]
    public async Task GetCombatInventorySnapshot_ModifiersCombatCannotApply_AreIgnored()
    {
        var reply = new CombatInventorySnapshot
        {
            EquipmentModifiers =
            {
                Equipped(Modifier(ModifierStat.Unspecified, ModifierType.Flat, 4)),
                Equipped(Modifier(ModifierStat.Defense, ModifierType.Unspecified, 4)),
                Equipped(Modifier((ModifierStat)99, ModifierType.Flat, 4)),
                Equipped(Modifier(ModifierStat.Defense, ModifierType.Flat, double.NaN)),
                Equipped(null),
            },
        };

        IReadOnlyList<StatModifier> modifiers = await ReadModifiersAsync(reply);

        modifiers.Should().BeEmpty();
    }

    private static WeaponModifier Modifier(ModifierStat stat, ModifierType type, double value) =>
        new()
        {
            Stat = stat,
            Type = type,
            Value = value,
        };

    private static CombatEquipmentModifier Equipped(WeaponModifier? modifier) =>
        new()
        {
            ItemId = Guid.NewGuid().ToString(),
            RunItemId = Guid.NewGuid().ToString(),
            Modifier = modifier,
        };

    private static async Task<IReadOnlyList<StatModifier>> ReadModifiersAsync(
        CombatInventorySnapshot reply
    )
    {
        Guid hero = Guid.NewGuid(),
            run = Guid.NewGuid();
        reply.HeroId = hero.ToString();
        reply.RunId = run.ToString();
        var rpc = new Mock<RewardCombatService.RewardCombatServiceClient>();
        rpc.Setup(c =>
                c.GetCombatInventorySnapshotAsync(
                    It.IsAny<GetCombatInventorySnapshotRequest>(),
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

        return (
            await client.GetCombatInventorySnapshotAsync(
                hero,
                run,
                TestContext.Current.CancellationToken
            )
        ).StatModifiers;
    }

    private static AsyncUnaryCall<ConsumeCombatConsumableReply> ConsumeReply(
        Task<ConsumeCombatConsumableReply> response
    ) =>
        new(
            response,
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => new Metadata(),
            () => { }
        );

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
            var power = new EquipmentPower
            {
                CatalogueCode = "watch-sword-5",
                Name = "Measured blow",
                Trigger = "Attack",
                Operation = "AttackDamage",
                Amount = 12,
                Threshold = 3,
                ChancePercent = 100,
                MaxStacks = 1,
            };
            reply.Powers.Add(power);
            var unknown = power.Clone();
            unknown.Operation = "FuturePower";
            reply.Powers.Add(unknown);
            reply.EquipmentLook = new CombatEquipmentLook
            {
                Items =
                {
                    new CombatEquippedItem
                    {
                        Type = "SWORD",
                        Name = "Sword",
                        Rarity = "RARE",
                        VisualKey = "sword",
                    },
                },
            };
        }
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
            inventory
                .Equipment.Should()
                .Equal(new FighterEquipmentItem("SWORD", "Sword", "RARE") { VisualKey = "sword" });
        else
            inventory.Equipment.Should().BeNull();
        if (equipped)
        {
            var passive = Assert.Single(inventory.Powers);
            Assert.Equal(PowerOperation.AttackDamage, passive.Operation);
            Assert.Equal(3, passive.Threshold);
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
