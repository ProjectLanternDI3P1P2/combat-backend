using Combat.Application.Exceptions;
using Combat.Application.Models.HeroCombat;
using Combat.Application.Ports;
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
    public async Task<int> ConsumeAsync(
        Guid heroId,
        Guid runId,
        Guid itemId,
        Guid commandId,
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
                },
                deadline: DateTime.UtcNow.AddSeconds(
                    configuration.GetValue("Grpc:Rewards:TimeoutSeconds", 5)
                ),
                cancellationToken: cancellationToken
            );
            return reply.RemainingQuantity;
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
            ActiveWeapon = MapWeapon(snapshot.ActiveWeapon),
            Items =
            [
                .. snapshot.Consumables.Select(item => new CombatInventoryItem
                {
                    ItemId = Guid.Parse(item.RunItemId),
                    Name = item.Name,
                    Category = item.Category,
                    Quantity = item.Quantity,
                    Effects = [.. item.Effects.Select(MapEffect)],
                }),
            ],
        };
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
