using Combat.Application.Exceptions;
using Combat.Application.Features.CombatUseCase.ReportCombatResult;
using Combat.Application.Ports;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Repositories;
using MediatR;
using ILogger = Serilog.ILogger;

namespace Combat.Application.Services;

/// <summary>
/// Runs the end-of-combat saga (ADR-0038). No distributed transaction: each step is a
/// local transaction in its owning service, and Combat records the step reached.
/// <list type="number">
/// <item>A won combat reserves its loot in Rewards.</item>
/// <item>The result is reported to Dungeon.</item>
/// <item>The loot is confirmed if Dungeon accepted the result, or released (compensation)
/// if Dungeon refused it for good.</item>
/// </list>
/// Network calls never run inside a transaction. A failed call leaves the step pending and
/// the retry repeats it with the same identifiers, so every service applies it once.
/// </summary>
public sealed class CombatResultReporter(
    ICombatInstanceRepository repository,
    IDungeonCombatResultClient dungeonClient,
    ICombatLootClient lootClient,
    ISender sender,
    ILogger logger
) : ICombatResultReporter
{
    private const int PendingBatchSize = 20;

    public async Task<bool> ReportAsync(Guid combatId, CancellationToken cancellationToken)
    {
        CombatInstance combat = await LoadAsync(combatId, cancellationToken);
        if (!combat.IsOver)
        {
            return false;
        }

        if (!combat.IsSettlementPending)
        {
            return true;
        }

        if (combat.RunId == Guid.Empty)
        {
            logger.Warning(
                "Combat {CombatId} has no dungeon run: nothing to report.",
                combat.CombatId
            );
            await sender.Send(new MarkCombatResultReportedCommand(combatId), cancellationToken);
            return true;
        }

        if (combat.LootStatus == CombatLootStatus.ReservePending)
        {
            if (!await ReserveLootAsync(combat, cancellationToken))
            {
                return false;
            }

            combat = await LoadAsync(combatId, cancellationToken);
        }

        if (combat.ResultReportedAt is null)
        {
            if (!await ReportResultAsync(combat, cancellationToken))
            {
                return false;
            }

            combat = await LoadAsync(combatId, cancellationToken);
        }

        return combat.LootStatus switch
        {
            CombatLootStatus.ConfirmPending => await SettleLootAsync(
                combat,
                confirm: true,
                cancellationToken
            ),
            CombatLootStatus.ReleasePending => await SettleLootAsync(
                combat,
                confirm: false,
                cancellationToken
            ),
            _ => true,
        };
    }

    public async Task ReportPendingAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> pending = await repository.ListPendingResultReportsAsync(
            PendingBatchSize,
            cancellationToken
        );
        foreach (Guid combatId in pending)
        {
            await ReportAsync(combatId, cancellationToken);
        }
    }

    private async Task<CombatInstance> LoadAsync(Guid combatId, CancellationToken cancellationToken) =>
        await repository.GetByIdAsync(combatId, cancellationToken)
        ?? throw new CombatNotFoundException(combatId);

    // Step 1. A hero whose inventory is full gets nothing: the combat still ends.
    private async Task<bool> ReserveLootAsync(
        CombatInstance combat,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<LootReservationRequest> requests = CombatLootPlan.For(combat);
        if (requests.Count == 0 || requests[0].Participants.Count == 0)
        {
            logger.Warning(
                "Combat {CombatId} was won but has no loot to reserve.",
                combat.CombatId
            );
            await sender.Send(
                new RecordCombatLootStepCommand(combat.CombatId, CombatLootStep.Abandoned),
                cancellationToken
            );
            return true;
        }

        try
        {
            foreach (LootReservationRequest request in requests)
            {
                LootReservation reservation = await lootClient.ReserveAsync(
                    request,
                    cancellationToken
                );
                if (reservation.FullInventoryHeroIds.Count > 0)
                {
                    logger.Warning(
                        "Combat {CombatId}: the loot of enemy {EnemyId} is lost for hero(es) {HeroIds}, whose inventory is full.",
                        combat.CombatId,
                        request.EnemyId,
                        reservation.FullInventoryHeroIds
                    );
                }
            }
        }
        catch (CombatLootRejectedException exception)
        {
            logger.Error(
                exception,
                "Combat {CombatId}: Rewards refused the loot for good; the combat ends without loot.",
                combat.CombatId
            );
            // The enemies reserved before the refusal are compensated first.
            if (!await TryReleaseAsync(combat, cancellationToken))
            {
                return false;
            }

            await sender.Send(
                new RecordCombatLootStepCommand(combat.CombatId, CombatLootStep.Abandoned),
                cancellationToken
            );
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.Error(
                exception,
                "Combat {CombatId}: the loot could not be reserved in Rewards; it will be retried.",
                combat.CombatId
            );
            return false;
        }

        await sender.Send(
            new RecordCombatLootStepCommand(combat.CombatId, CombatLootStep.Reserved),
            cancellationToken
        );
        logger.Information(
            "Combat {CombatId}: loot of {EnemyCount} enemy(ies) reserved in Rewards.",
            combat.CombatId,
            requests.Count
        );
        return true;
    }

    private async Task<bool> TryReleaseAsync(
        CombatInstance combat,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await lootClient.ReleaseAsync(
                combat.RunId,
                CombatLootPlan.EnemyIds(combat),
                cancellationToken
            );
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.Error(
                exception,
                "Combat {CombatId}: the partially reserved loot could not be released; it will be retried.",
                combat.CombatId
            );
            return false;
        }
    }

    // Step 2.
    private async Task<bool> ReportResultAsync(
        CombatInstance combat,
        CancellationToken cancellationToken
    )
    {
        CombatResultReport report = BuildReport(combat);
        try
        {
            string runStatus = await dungeonClient.ReportAsync(report, cancellationToken);
            await sender.Send(
                new MarkCombatResultReportedCommand(combat.CombatId),
                cancellationToken
            );
            logger.Information(
                "Combat {CombatId} result {Result} reported to Dungeon for run {RunId}, encounter {EncounterId}: run status {RunStatus}, {DefeatedCount} defeated mob(s).",
                combat.CombatId,
                combat.Result,
                combat.RunId,
                combat.EncounterId,
                runStatus,
                report.DefeatedElementIds.Count
            );
            return true;
        }
        catch (CombatResultRejectedException exception)
        {
            // A definitive refusal is an answer: the report is closed, and the reserved loot
            // is released by the next step.
            logger.Error(
                exception,
                "Combat {CombatId}: Dungeon refused the result for good; the report is closed.",
                combat.CombatId
            );
            await sender.Send(
                new MarkCombatResultRejectedCommand(combat.CombatId),
                cancellationToken
            );
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.Error(
                exception,
                "Combat {CombatId} result could not be reported to Dungeon for run {RunId}; it stays pending and will be retried.",
                combat.CombatId,
                combat.RunId
            );
            return false;
        }
    }

    // Step 3: confirmation, or compensation.
    private async Task<bool> SettleLootAsync(
        CombatInstance combat,
        bool confirm,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<Guid> enemyIds = CombatLootPlan.EnemyIds(combat);
        string operation = confirm ? "confirmed" : "released";
        try
        {
            if (confirm)
            {
                await lootClient.ConfirmAsync(combat.RunId, enemyIds, cancellationToken);
            }
            else
            {
                await lootClient.ReleaseAsync(combat.RunId, enemyIds, cancellationToken);
            }
        }
        catch (CombatLootRejectedException exception)
        {
            // Rewards already settled the loot the other way: retrying cannot fix it, the
            // combat is closed and the inconsistency is left to an operator.
            logger.Error(
                exception,
                "Combat {CombatId}: Rewards refused to have the loot {Operation}; manual check required.",
                combat.CombatId,
                operation
            );
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.Error(
                exception,
                "Combat {CombatId}: the loot could not be {Operation} in Rewards; it will be retried.",
                combat.CombatId,
                operation
            );
            return false;
        }

        await sender.Send(
            new RecordCombatLootStepCommand(combat.CombatId, CombatLootStep.Settled),
            cancellationToken
        );
        logger.Information(
            "Combat {CombatId}: loot of {EnemyCount} enemy(ies) {Operation}.",
            combat.CombatId,
            enemyIds.Count,
            operation
        );
        return true;
    }

    private static CombatResultReport BuildReport(CombatInstance combat) =>
        new(
            combat.CombatId,
            combat.CombatId,
            combat.RunId,
            combat.EncounterId,
            combat.Result!.Value,
            combat.EndedAt,
            [
                .. combat
                    .Fighters.Where(fighter => fighter.Type == FighterType.Hero)
                    .Select(fighter => new HeroFinalState(
                        fighter.ExternalId,
                        fighter.CurrentHp,
                        fighter.CurrentMana,
                        fighter.IsKnockedOut
                    )),
            ],
            [
                .. combat
                    .Fighters.Where(fighter =>
                        fighter.Type == FighterType.Monster && fighter.IsKnockedOut
                    )
                    .Select(fighter => fighter.ExternalId),
            ]
        );
}
