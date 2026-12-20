using Combat.Application.Abstractions;

namespace Combat.Application.Features.CombatUseCase.PassExpiredTurns;

/// <summary>
/// Passes the hero turns of a combat whose deadline is over. Answers the new state, or null when
/// nothing was overdue (another instance, or the player, got there first).
/// </summary>
public sealed record PassExpiredTurnsCommand(Guid CombatId) : ICommand<CombatView?>;
