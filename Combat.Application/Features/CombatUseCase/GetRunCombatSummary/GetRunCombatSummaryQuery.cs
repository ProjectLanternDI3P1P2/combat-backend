using MediatR;

namespace Combat.Application.Features.CombatUseCase.GetRunCombatSummary;

public sealed record GetRunCombatSummaryQuery(Guid RunId, Guid PlayerId)
    : IRequest<RunCombatSummary>;
