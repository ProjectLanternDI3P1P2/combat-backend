using Combat.Application.Abstractions;

namespace Combat.Application.Features.CombatUseCase.ReportCombatResult;

/// <summary>Records that Dungeon refused the result of a finished combat for good.</summary>
public sealed record MarkCombatResultRejectedCommand(Guid CombatId) : ICommand;
