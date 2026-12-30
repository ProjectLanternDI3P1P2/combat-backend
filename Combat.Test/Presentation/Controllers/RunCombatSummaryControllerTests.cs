using Combat.Application.Features.CombatUseCase.GetRunCombatSummary;
using Combat.Application.Ports;
using Combat.Presentation.Controllers;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace Combat.Test.Presentation.Controllers;

public sealed class RunCombatSummaryControllerTests
{
    [Fact]
    public async Task MissingIdentityDoesNotQueryTheRun()
    {
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        var identity = new Mock<IPlayerIdentityClient>(MockBehavior.Strict);
        var controller = new RunCombatSummaryController(mediator.Object, identity.Object);
        Assert.IsType<UnauthorizedResult>(
            await controller.Get(Guid.NewGuid(), null, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task ResolvesTheTrustedIdentityBeforeReadingTheSummary()
    {
        var token = TestContext.Current.CancellationToken;
        var run = Guid.NewGuid();
        var player = Guid.NewGuid();
        var summary = new RunCombatSummary(run, true, new RunCombatTotals(), []);
        var mediator = new Mock<IMediator>();
        mediator
            .Setup(m => m.Send(new GetRunCombatSummaryQuery(run, player), token))
            .ReturnsAsync(summary);
        var identity = new Mock<IPlayerIdentityClient>();
        identity.Setup(i => i.ResolvePlayerIdAsync("trusted-subject", token)).ReturnsAsync(player);
        var result = await new RunCombatSummaryController(mediator.Object, identity.Object).Get(
            run,
            "trusted-subject",
            token
        );
        Assert.Same(summary, Assert.IsType<OkObjectResult>(result).Value);
    }
}
