using Combat.Application.Exceptions;
using Combat.Application.Models.HeroCombat;
using Combat.Application.Ports;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Reward.Contracts.V1;
using InventorySnapshot = Combat.Application.Models.HeroCombat.CombatInventorySnapshot;

namespace Combat.Infrastructure.ExternalServices.Rewards;

public sealed class RewardsInventoryClient(
    RewardCombatService.RewardCombatServiceClient client,
    IConfiguration configuration
) : ICombatInventoryClient
{
    public async Task<InventoryDebit> ConsumeAsync(
        Guid heroId,
        Guid runId,
        Guid itemId,
        Guid commandId,
        Guid combatId,
        Guid playerId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reply = await client.ConsumeCombatConsumableAsync(
                new ConsumeCombatConsumableRequest
                {
                    HeroId = heroId.ToString(),
                    RunId = runId.ToString(),
                    RunItemId = itemId.ToString(),
                    IdempotencyKey = commandId.ToString(),
                    CombatId = combatId.ToString(),
                    UseId = commandId.ToString(),
                    ActionId = commandId.ToString(),
                    PlayerId = playerId.ToString(),
                },
                deadline: DateTime.UtcNow.AddSeconds(
                    configuration.GetValue("Grpc:Rewards:TimeoutSeconds", 5)
                ),
                cancellationToken: cancellationToken
            );
            // Older Reward versions only echoed the stack and quantity.
            if (
                (reply.UseId.Length > 0 && reply.UseId != commandId.ToString())
                || (reply.RunItemId.Length > 0 && reply.RunItemId != itemId.ToString())
            )
                throw new InvalidHeroCombatDataException(
                    heroId,
                    ["Reward confirmed a different combat item use."]
                );
            return new InventoryDebit(reply.RemainingQuantity, reply.AppliedAt?.ToDateTimeOffset());
        }
        catch (RpcException exception)
            when (exception.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new ExternalServiceUnavailableException("Rewards", exception);
        }
        catch (RpcException exception)
            when (exception.StatusCode
                    is StatusCode.NotFound
                        or StatusCode.FailedPrecondition
                        or StatusCode.AlreadyExists
            )
        {
            throw new ConsumableRejectedException(exception.Status.Detail, exception);
        }
    }

    public async Task<InventorySnapshot> GetCombatInventorySnapshotAsync(
        Guid heroId,
        Guid runId,
        CancellationToken cancellationToken
    )
    {
        Reward.Contracts.V1.CombatInventorySnapshot snapshot;
        try
        {
            snapshot = await client.GetCombatInventorySnapshotAsync(
                new GetCombatInventorySnapshotRequest
                {
                    HeroId = heroId.ToString(),
                    RunId = runId.ToString(),
                },
                deadline: DateTime.UtcNow.AddSeconds(
                    configuration.GetValue("Grpc:Rewards:TimeoutSeconds", 5)
                ),
                cancellationToken: cancellationToken
            );
        }
        catch (RpcException exception)
            when (exception.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new ExternalServiceUnavailableException("Rewards", exception);
        }

        if (
            !Guid.TryParse(snapshot.HeroId, out var owner)
            || owner != heroId
            || !Guid.TryParse(snapshot.RunId, out var run)
            || run != runId
        )
        {
            throw new InvalidHeroCombatDataException(
                heroId,
                ["Rewards returned inventory for a different hero or run."]
            );
        }

        return new InventorySnapshot
        {
            HeroId = heroId,
            Powers = snapshot.Powers.Select(MapPower).OfType<PassivePower>().ToArray(),
            ActiveWeapon = MapWeapon(snapshot.ActiveWeapon),
            Equipment = snapshot
                .EquipmentLook?.Items.Select(item => new FighterEquipmentItem(
                    item.Type,
                    item.Name,
                    item.Rarity
                )
                {
                    VisualKey = item.VisualKey,
                })
                .ToArray(),
            StatModifiers =
            [
                .. MapModifiers(snapshot.ActiveWeapon?.Modifiers ?? [], StatModifierSource.Weapon),
                .. MapModifiers(
                    snapshot
                        .EquipmentModifiers.Select(equipped => equipped.Modifier)
                        .Concat(snapshot.SetModifiers),
                    StatModifierSource.Equipment
                ),
            ],
            Items =
            [
                .. snapshot.Consumables.Select(item => new CombatInventoryItem
                {
                    ItemId = Guid.Parse(item.RunItemId),
                    DefinitionId =
                        Guid.TryParse(item.ItemId, out var definition) && definition != Guid.Empty
                            ? definition
                            : null,
                    Name = item.Name,
                    Category = item.Category,
                    Quantity = item.Quantity,
                    Effects = [.. item.Effects.Select(MapEffect)],
                }),
            ],
        };
    }

    // A newer Reward service may know powers this Combat version cannot yet resolve.
    // Keep the underlying equipment and its ordinary modifiers in that case.
    private static PassivePower? MapPower(EquipmentPower p)
    {
        if (
            string.IsNullOrWhiteSpace(p.CatalogueCode)
            || p.Amount is <= 0 or > 500
            || p.Threshold is < 1 or > 100
            || p.ChancePercent is < 1 or > 100
            || p.CooldownRounds is < 0 or > 100
            || p.Duration is < 0 or > 100
            || p.MaxStacks is < 1 or > 20
            || !Enum.TryParse<PowerTrigger>(p.Trigger, out var trigger)
            || !Enum.IsDefined(trigger)
            || !Enum.TryParse<PowerOperation>(p.Operation, out var operation)
            || !Enum.IsDefined(operation)
        )
            return null;
        return new PassivePower(
            p.CatalogueCode,
            p.Name,
            p.Description,
            trigger,
            operation,
            p.Amount,
            p.Threshold,
            p.CooldownRounds,
            p.ChancePercent,
            p.Duration,
            p.MaxStacks
        );
    }

    private static FighterWeapon? MapWeapon(CombatWeapon? weapon)
    {
        if (weapon is null)
        {
            return null;
        }

        Guid? instanceId = weapon.HasItemInstanceId ? Guid.Parse(weapon.ItemInstanceId) : null;
        return new FighterWeapon(
            Guid.Parse(weapon.ItemId),
            instanceId,
            weapon.Name,
            weapon.BaseDamage
        )
        {
            Scaling = weapon.Scaling is { } scale
                ? new WeaponCoefficients(
                    scale.Strength,
                    scale.Agility,
                    scale.Intelligence,
                    scale.Magical
                )
                : null,
        };
    }

    private static IEnumerable<StatModifier> MapModifiers(
        IEnumerable<WeaponModifier?> modifiers,
        StatModifierSource source
    ) => modifiers.Select(modifier => MapModifier(modifier, source)).OfType<StatModifier>();

    /// <returns>Null for a modifier Combat does not know how to apply: it must not block a combat.</returns>
    private static StatModifier? MapModifier(WeaponModifier? modifier, StatModifierSource source)
    {
        FighterStat? stat = modifier?.Stat switch
        {
            ModifierStat.Attack => FighterStat.Attack,
            ModifierStat.Defense => FighterStat.Defense,
            ModifierStat.Speed => FighterStat.Speed,
            ModifierStat.MaxHp => FighterStat.MaxHp,
            ModifierStat.MaxMana => FighterStat.MaxMana,
            ModifierStat.Strength => FighterStat.Strength,
            ModifierStat.Endurance => FighterStat.Endurance,
            ModifierStat.Agility => FighterStat.Agility,
            ModifierStat.Intelligence => FighterStat.Intelligence,
            ModifierStat.MagicPower => FighterStat.MagicPower,
            ModifierStat.CritChance => FighterStat.CritChance,
            ModifierStat.CritDamage => FighterStat.CritDamage,
            ModifierStat.Penetration => FighterStat.Penetration,
            ModifierStat.LifeSteal => FighterStat.LifeSteal,
            ModifierStat.Accuracy => FighterStat.Accuracy,
            ModifierStat.Execution => FighterStat.Execution,
            ModifierStat.MagicResistance => FighterStat.MagicResistance,
            ModifierStat.BlockChance => FighterStat.BlockChance,
            ModifierStat.BlockPower => FighterStat.BlockPower,
            ModifierStat.Dodge => FighterStat.Dodge,
            ModifierStat.HpRegen => FighterStat.HpRegen,
            ModifierStat.Thorns => FighterStat.Thorns,
            ModifierStat.ManaRegen => FighterStat.ManaRegen,
            ModifierStat.ManaCostReduction => FighterStat.ManaCostReduction,
            ModifierStat.HealingPower => FighterStat.HealingPower,
            ModifierStat.HealingReceived => FighterStat.HealingReceived,
            ModifierStat.Initiative => FighterStat.Initiative,
            ModifierStat.StatusResistance => FighterStat.StatusResistance,
            ModifierStat.EffectDuration => FighterStat.EffectDuration,
            _ => null,
        };

        if (
            modifier is null
            || stat is null
            || modifier.Type is not (ModifierType.Flat or ModifierType.Percent)
            || !double.IsFinite(modifier.Value)
        )
        {
            return null;
        }

        return new StatModifier(
            stat.Value,
            modifier.Type == ModifierType.Percent,
            modifier.Value,
            source
        );
    }

    private static ItemEffect MapEffect(ConsumableEffect effect)
    {
        var kind = effect.EffectCode switch
        {
            ConsumableEffectCode.ConsumableEffectRestoreHp => ItemEffectKind.RestoreHp,
            ConsumableEffectCode.ConsumableEffectRestoreMana => ItemEffectKind.RestoreMana,
            ConsumableEffectCode.ConsumableEffectRegenHp => ItemEffectKind.RegenHp,
            ConsumableEffectCode.ConsumableEffectBuffAttack => ItemEffectKind.BuffAttack,
            ConsumableEffectCode.ConsumableEffectBuffDefense => ItemEffectKind.BuffDefense,
            _ => ItemEffectKind.Unsupported,
        };

        if (effect.ValueType is not (ModifierType.Flat or ModifierType.Percent))
        {
            kind = ItemEffectKind.Unsupported;
        }

        return new ItemEffect(
            kind,
            effect.ValueType == ModifierType.Percent,
            effect.Value,
            effect.DurationTurns
        );
    }
}
