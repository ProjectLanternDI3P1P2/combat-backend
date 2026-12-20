using Combat.Application.Exceptions;
using Combat.Domain.Entities;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using MediatR;
using ILogger = Serilog.ILogger;

namespace Combat.Application.Features.CombatUseCase.PassExpiredTurns;

public sealed class PassExpiredTurnsCommandHandler(
    ICombatInstanceRepository repository,
    IDice dice,
    IClock clock,
    ILogger logger
) : IRequestHandler<PassExpiredTurnsCommand, CombatView?>
{
    public async Task<CombatView?> Handle(
        PassExpiredTurnsCommand request,
        CancellationToken cancellationToken
    )
    {
        CombatInstance combat = await repository.GetByIdAsync(request.CombatId, cancellationToken)
            ?? throw new CombatNotFoundException(request.CombatId);

        IReadOnlyList<FightEvent> passed = combat.ApplyExpiredTurns(dice, clock.UtcNow);
        if (passed.Count == 0)
        {
            return null;
        }

        await repository.UpdateAsync(combat, cancellationToken);
        logger.Information(
            "Combat {CombatId}: overdue turns passed by the timer, {EventCount} events, turn {Turn}, status {Status}.",
            combat.CombatId,
            passed.Count,
            combat.Turn,
            combat.Status
        );
        return CombatView.From(combat);
    }
}
