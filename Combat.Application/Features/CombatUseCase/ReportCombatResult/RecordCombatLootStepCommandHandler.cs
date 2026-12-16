using Combat.Application.Exceptions;
using Combat.Domain.Entities;
using Combat.Domain.Repositories;
using MediatR;

namespace Combat.Application.Features.CombatUseCase.ReportCombatResult;

public sealed class RecordCombatLootStepCommandHandler(ICombatInstanceRepository repository)
    : IRequestHandler<RecordCombatLootStepCommand>
{
    public async Task Handle(
        RecordCombatLootStepCommand request,
        CancellationToken cancellationToken
    )
    {
        CombatInstance combat =
            await repository.GetByIdAsync(request.CombatId, cancellationToken)
            ?? throw new CombatNotFoundException(request.CombatId);

        switch (request.Step)
        {
            case CombatLootStep.Reserved:
                combat.MarkLootReserved();
                break;
            case CombatLootStep.Abandoned:
                combat.AbandonLoot();
                break;
            case CombatLootStep.Settled:
                combat.MarkLootSettled();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), request.Step, null);
        }

        await repository.UpdateAsync(combat, cancellationToken);
    }
}
