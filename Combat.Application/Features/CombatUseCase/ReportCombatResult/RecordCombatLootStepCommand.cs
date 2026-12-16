using Combat.Application.Abstractions;

namespace Combat.Application.Features.CombatUseCase.ReportCombatResult;

/// <summary>Records the answer of Rewards to a step of the end-of-combat saga.</summary>
public sealed record RecordCombatLootStepCommand(Guid CombatId, CombatLootStep Step) : ICommand;

public enum CombatLootStep
{
    /// <summary>Rewards reserved the loot of every defeated enemy.</summary>
    Reserved,

    /// <summary>Rewards refused the reservation for good: the combat ends without loot.</summary>
    Abandoned,

    /// <summary>Rewards confirmed or released the loot, as the result decided.</summary>
    Settled,
}
