using Combat.Domain.Repositories;
using MediatR;

namespace Combat.Application.Features.CombatUseCase.GetRunCombatSummary;

public sealed class GetRunCombatSummaryQueryHandler(ICombatInstanceRepository repository)
    : IRequestHandler<GetRunCombatSummaryQuery, RunCombatSummary>
{
    public async Task<RunCombatSummary> Handle(
        GetRunCombatSummaryQuery request,
        CancellationToken cancellationToken
    )
    {
        var combats = await repository.GetByRunIdAsync(request.RunId, cancellationToken);
        // A knocked-out participant remains a spectator. Unknown runs and outsiders
        // receive the same response, without disclosing that a run exists.
        if (request.PlayerId == Guid.Empty || !combats.Any(c => c.CanBeJoinedBy(request.PlayerId)))
            throw new KeyNotFoundException("No combat recap is available for this run.");
        return RunCombatSummary.From(request.RunId, combats);
    }
}
