using Combat.Application.Services;
using Combat.Presentation.Hubs;
using FluentAssertions;
using MediatR;
using Moq;
using Serilog.Core;

namespace Combat.Test.Presentation.Hubs;

public sealed class CombatHubTests
{
    private readonly Mock<IMediator> _mediator = new();
    private readonly CombatHub _hub;

    public CombatHubTests()
    {
        _hub = new CombatHub(_mediator.Object, Mock.Of<ICombatResultReporter>(), Logger.None);
    }

    [Theory]
    [InlineData("flee")]
    [InlineData("Flee")]
    [InlineData("escape")]
    public async Task SubmitAction_AnyWayToFlee_IsRefusedAndTheCombatIsLeftAlone(string type)
    {
        CombatCommandResult result = await _hub.SubmitAction(
            new SubmitActionRequest(
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                type,
                null,
                null
            )
        );

        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(CombatCommandErrorCodes.Validation);
        result.Snapshot.Should().BeNull();
        _mediator.VerifyNoOtherCalls();
    }
}
