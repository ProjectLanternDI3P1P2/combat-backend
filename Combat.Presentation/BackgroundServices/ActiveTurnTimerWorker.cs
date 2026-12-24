using Combat.Application.Features.CombatUseCase;
using Combat.Application.Features.CombatUseCase.PassExpiredTurns;
using Combat.Application.Models;
using Combat.Application.Services;
using Combat.Domain.Enums;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using Combat.Presentation.Hubs;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ILogger = Serilog.ILogger;

namespace Combat.Presentation.BackgroundServices;

/// <summary>
/// Passes the hero turns whose deadline is over without waiting for someone to ask: a player who
/// left no longer holds the fight (ADR-GLOB-014). Every instance runs it. Two instances may pick
/// the same combat; the row version lets one save and the other skip it, and a turn already
/// passed is not overdue any more.
/// </summary>
public sealed class ActiveTurnTimerWorker(
    IServiceScopeFactory scopeFactory,
    IHubContext<CombatHub, ICombatClient> hub,
    IOptions<CombatOptions> options,
    ILogger logger
) : BackgroundService
{
    private const int BatchSize = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            TimeSpan.FromSeconds(Math.Max(1, options.Value.TimerTickSeconds))
        );
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await PassOverdueTurnsAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.Error(exception, "The turn timer could not look for overdue turns.");
            }
        }
    }

    /// <returns>How many combats moved on.</returns>
    public async Task<int> PassOverdueTurnsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> overdue;
        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            overdue = await scope
                .ServiceProvider.GetRequiredService<ICombatInstanceRepository>()
                .ListOverdueAsync(
                    scope.ServiceProvider.GetRequiredService<IClock>().UtcNow,
                    BatchSize,
                    cancellationToken
                );
        }

        int moved = 0;
        foreach (Guid combatId in overdue)
        {
            if (await PassAsync(combatId, cancellationToken))
            {
                moved++;
            }
        }

        return moved;
    }

    private async Task<bool> PassAsync(Guid combatId, CancellationToken cancellationToken)
    {
        // One scope per combat: a failure on one never carries over to the next.
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        try
        {
            CombatView? view = await scope
                .ServiceProvider.GetRequiredService<ISender>()
                .Send(new PassExpiredTurnsCommand(combatId), cancellationToken);
            if (view is null)
            {
                return false;
            }

            await hub
                .Clients.Group(CombatHub.GroupName(combatId))
                .CombatStateChanged(CombatSnapshotDto.From(view));
            if (view.Status == CombatStatus.Completed)
            {
                await scope
                    .ServiceProvider.GetRequiredService<ICombatResultReporter>()
                    .ReportAsync(combatId, CancellationToken.None);
            }

            return true;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            logger.Debug(
                exception,
                "Combat {CombatId} changed while its turn was passed; skipped.",
                combatId
            );
            return false;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A failed report stays pending: PendingCombatReportsWorker retries it.
            logger.Error(
                exception,
                "Combat {CombatId}: the overdue turn could not be passed.",
                combatId
            );
            return false;
        }
    }
}
