using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;

namespace Combat.Application.Features.CombatUseCase.GetRunCombatSummary;

/// <summary>Effective, persisted combat facts; no client predictions or damage estimates.</summary>
public sealed record RunCombatSummary(
    Guid RunId,
    bool IsComplete,
    RunCombatTotals Totals,
    IReadOnlyList<RunCombatHero> Heroes
)
{
    public DateTimeOffset? LastCombatEndedAt { get; init; }

    public static RunCombatSummary From(Guid runId, IReadOnlyList<CombatInstance> combats)
    {
        var facts = combats
            .SelectMany(combat => combat.Events.Select(e => Fact.Of(combat, e)))
            .ToArray();
        var defeated = combats
            .SelectMany(c => c.Fighters)
            .Where(f => !f.IsHero && f.CurrentHp == 0)
            .ToArray();
        var totals = new RunCombatTotals
        {
            Combats = combats.Count,
            Victories = combats.Count(c => c.Result == CombatResult.Victory),
            Defeats = combats.Count(c => c.Result == CombatResult.Defeat),
            Rounds = combats.Sum(c => (long)c.Round),
            DamageDealt = facts.Where(f => f.IsHeroDamage).Sum(f => (long)f.Event.Amount),
            DamageTaken = facts
                .Where(f => f.Event.Type == FightEventType.Damaged && f.Target?.IsHero == true)
                .Sum(f => (long)f.Event.Amount),
            HealingDone = facts.Where(f => f.IsHeroHealing).Sum(f => (long)f.Event.Amount),
            ManaRestored = facts
                .Where(f => f.Event.Type == FightEventType.ManaRestored && f.Target?.IsHero == true)
                .Sum(f => (long)f.Event.Amount),
            EnemiesDefeated = defeated.Length,
            BossesDefeated = defeated.Count(f =>
                f.InitialState.MonsterClass == MonsterClass.Boss || f.Visual.IsBoss
            ),
            SubBossesDefeated = defeated.Count(f =>
                f.InitialState.MonsterClass == MonsterClass.SubBoss && !f.Visual.IsBoss
            ),
            CriticalHits = facts.Count(f => f.IsHeroDamage && f.Event.IsCritical),
            Attacks = facts.Count(f =>
                f.Actor?.IsHero == true && f.Event.Type == FightEventType.Attacked
            ),
            AbilitiesUsed = facts.Count(f =>
                f.Actor?.IsHero == true && f.Event.Type == FightEventType.AbilityUsed
            ),
            ItemsUsed = facts.Count(f =>
                f.Actor?.IsHero == true && f.Event.Type == FightEventType.ItemUsed
            ),
        };
        var heroes = combats
            .SelectMany(c => c.Fighters)
            .Where(f => f.IsHero)
            .GroupBy(f => f.ExternalId)
            .Select(group =>
            {
                var latest = group.Last();
                return new RunCombatHero(
                    group.Key,
                    latest.Name,
                    latest.Visual.ClassCode,
                    latest.Level,
                    facts
                        .Where(f => f.IsHeroDamage && f.Actor!.ExternalId == group.Key)
                        .Sum(f => (long)f.Event.Amount),
                    facts
                        .Where(f => f.IsHeroHealing && f.Actor!.ExternalId == group.Key)
                        .Sum(f => (long)f.Event.Amount),
                    combats
                        .Where(c =>
                            c.Result == CombatResult.Victory
                            && c.Fighters.Any(f => f.IsHero && f.ExternalId == group.Key)
                        )
                        .Select(c => c.CombatId)
                        .Distinct()
                        .ToArray()
                );
            })
            .ToArray();
        return new RunCombatSummary(runId, combats.All(c => c.IsOver), totals, heroes)
        {
            LastCombatEndedAt = combats.Max(c => c.EndedAt),
        };
    }

    private sealed record Fact(FightEvent Event, Fighter? Actor, Fighter? Target)
    {
        public bool IsHeroDamage =>
            Event.Type == FightEventType.Damaged
            && Actor?.IsHero == true
            && Target?.IsHero == false;
        public bool IsHeroHealing =>
            Event.Type == FightEventType.Healed && Actor?.IsHero == true && Target?.IsHero == true;

        public static Fact Of(CombatInstance combat, FightEvent e) =>
            new(
                e,
                combat.Fighters.FirstOrDefault(f => f.FighterId == e.ActorId),
                combat.Fighters.FirstOrDefault(f => f.FighterId == e.TargetId)
            );
    }
}

public sealed record RunCombatTotals
{
    public int Combats { get; init; }
    public int Victories { get; init; }
    public int Defeats { get; init; }
    public long Rounds { get; init; }
    public long DamageDealt { get; init; }
    public long DamageTaken { get; init; }
    public long HealingDone { get; init; }
    public long ManaRestored { get; init; }
    public int EnemiesDefeated { get; init; }
    public int BossesDefeated { get; init; }
    public int SubBossesDefeated { get; init; }
    public int CriticalHits { get; init; }
    public int Attacks { get; init; }
    public int AbilitiesUsed { get; init; }
    public int ItemsUsed { get; init; }
}

public sealed record RunCombatHero(
    Guid HeroId,
    string Name,
    string? ClassCode,
    int Level,
    long DamageDealt,
    long HealingDone,
    IReadOnlyList<Guid> WonCombatIds
);
