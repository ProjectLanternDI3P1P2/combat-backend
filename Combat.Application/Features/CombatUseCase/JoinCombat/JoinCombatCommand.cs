using Combat.Application.Abstractions;

namespace Combat.Application.Features.CombatUseCase.JoinCombat;

/// <summary>
/// Returns the current state of a combat to a client that joins or reconnects. A command,
/// not a query: the turns whose deadline is over are passed first (safety net: the active timer normally got there first).
/// </summary>
/// <param name="CallerPlayerId">Player behind the connection; it must own a hero of the combat.</param>
public sealed record JoinCombatCommand(Guid CombatId, Guid CallerPlayerId) : ICommand<CombatView>;
