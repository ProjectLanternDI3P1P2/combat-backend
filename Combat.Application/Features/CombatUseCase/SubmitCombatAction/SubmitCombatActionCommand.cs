using Combat.Application.Abstractions;
using Combat.Domain.Enums;

namespace Combat.Application.Features.CombatUseCase.SubmitCombatAction;

/// <summary>The active hero acts; the monsters' turns that follow are resolved too.</summary>
/// <param name="CommandId">Idempotency key: a replay returns the first outcome, applied once.</param>
/// <param name="CallerPlayerId">Player behind the connection; it must own the acting hero.</param>
public sealed record SubmitCombatActionCommand(
    Guid CombatId,
    Guid CommandId,
    Guid ActorId,
    Guid CallerPlayerId,
    FightActionType Type,
    Guid? TargetId,
    string? AbilityCode,
    Guid? ItemId = null
) : ICommand<CombatActionResult>;
