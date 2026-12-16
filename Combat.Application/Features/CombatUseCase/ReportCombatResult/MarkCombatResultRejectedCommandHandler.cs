using Combat.Application.Exceptions;
using Combat.Domain.Entities;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using MediatR;

namespace Combat.Application.Features.CombatUseCase.ReportCombatResult;

public sealed class MarkCombatResultRejectedCommandHandler(
    ICombatInstanceRepository repository,
    IClock clock
) : IRequestHandler<MarkCombatResultRejectedCommand>
{
    public async Task Handle(
        MarkCombatResultRejectedCommand request,
        CancellationToken cancellationToken
    )
    {
        CombatInstance combat =
            await repository.GetByIdAsync(request.CombatId, cancellationToken)
            ?? throw new CombatNotFoundException(request.CombatId);
        combat.MarkResultRejected(clock.UtcNow);
        await repository.UpdateAsync(combat, cancellationToken);
    }
}
