using Combat.Application.Features.CombatUseCase.GetRunCombatSummary;
using Combat.Application.Ports;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Combat.Presentation.Controllers;

[ApiController]
[Route("api/v1/combats/runs/{runId:guid}/summary")]
public sealed class RunCombatSummaryController(IMediator mediator, IPlayerIdentityClient identity)
    : ControllerBase
{
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Get(
        Guid runId,
        [FromHeader(Name = "X-User-Id")] string? userId,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized();
        var playerId = await identity.ResolvePlayerIdAsync(userId, cancellationToken);
        if (playerId is null)
            return NotFound();
        return Ok(
            await mediator.Send(
                new GetRunCombatSummaryQuery(runId, playerId.Value),
                cancellationToken
            )
        );
    }
}
