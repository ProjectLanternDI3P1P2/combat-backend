using Combat.Application.Exceptions;
using Combat.Application.Models;
using Combat.Application.Services;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Repositories;
using Combat.Domain.Services;
using MediatR;
using Microsoft.Extensions.Options;
using ILogger = Serilog.ILogger;

namespace Combat.Application.Features.CombatUseCase.CreateCombat;

public sealed class CreateCombatCommandHandler(
    ICombatInstanceRepository combatInstanceRepository,
    IHeroFighterInitializer heroFighterInitializer,
    IMonsterDefinitionRepository monsterDefinitionRepository,
    IOptions<MonsterGenerationOptions> monsterOptions,
    IOptions<CombatOptions> combatOptions,
    IDice dice,
    IClock clock,
    ILogger logger
) : IRequestHandler<CreateCombatCommand, CreateCombatResult>
{
    public async Task<CreateCombatResult> Handle(
        CreateCombatCommand request,
        CancellationToken cancellationToken
    )
    {
        // The second request waits here, then finds the combat of the first instead of failing on
        // a duplicate key.
        await combatInstanceRepository.LockEncounterAsync(request.EncounterId, cancellationToken);
        CombatInstance? replayedCombat = await combatInstanceRepository.GetByCommandIdAsync(
            request.CommandId,
            cancellationToken
        );
        if (replayedCombat is not null)
        {
            EnsureSameRequest(replayedCombat, request);
            logger.Information(
                "Combat {CombatId} replayed for command {CommandId}.",
                replayedCombat.CombatId,
                request.CommandId
            );
            return CreateCombatResult.From(replayedCombat);
        }

        CombatInstance? combatOfEncounter = await combatInstanceRepository.GetByEncounterIdAsync(
            request.EncounterId,
            cancellationToken
        );
        if (combatOfEncounter is not null)
        {
            EnsureSameRequest(combatOfEncounter, request);
            logger.Information(
                "Encounter {EncounterId} already produced combat {CombatId}.",
                request.EncounterId,
                combatOfEncounter.CombatId
            );
            return CreateCombatResult.From(combatOfEncounter);
        }

        List<Fighter> fighters = [];
        foreach (EncounterParticipant participant in request.Participants)
        {
            var hero = await InitializeHeroAsync(participant, request.RunId, cancellationToken);
            var survival = hero.Traits.Gear?.Powers.FirstOrDefault(p =>
                p.Operation == Domain.ValueObjects.PowerOperation.LastStand
            );
            if (survival is not null)
                survival.Spent = await combatInstanceRepository.HasSpentLastStandAsync(
                    request.RunId,
                    hero.ExternalId,
                    cancellationToken
                );
            fighters.Add(hero);
        }

        fighters.AddRange(await CreateMonstersAsync(request, cancellationToken));

        DateTimeOffset now = clock.UtcNow;
        CombatInstance combat = CombatInstance.Create(
            Guid.NewGuid(),
            request.SessionId,
            request.EncounterId,
            request.CommandId,
            request.EncounterType,
            fighters,
            now,
            new CombatContext(
                request.RunId,
                request.Floor,
                request.RoomId,
                request.SpectatorPlayerIds,
                request.RoomKey
            )
        );
        combat.Start(dice, now, combatOptions.Value.TurnDurationSeconds);

        await combatInstanceRepository.AddAsync(combat, cancellationToken);

        logger.Information(
            "Combat {CombatId} created for run {RunId}, session {SessionId}, encounter {EncounterId} ({EncounterType}, floor {Floor}): {HeroCount} hero(s), {MonsterCount} monster(s), status {Status}.",
            combat.CombatId,
            combat.RunId,
            combat.SessionId,
            combat.EncounterId,
            combat.EncounterType,
            combat.Floor,
            request.Participants.Count,
            request.Monsters.Count,
            combat.Status
        );

        return CreateCombatResult.From(combat);
    }

    private async Task<List<Fighter>> CreateMonstersAsync(
        CreateCombatCommand request,
        CancellationToken cancellationToken
    )
    {
        Dictionary<MonsterClass, IReadOnlyList<MonsterDefinition>> definitionsByClass = [];
        List<Fighter> monsters = [];
        foreach (EncounterMonster monster in request.Monsters)
        {
            MonsterClass monsterClass = monster switch
            {
                { IsMiniBoss: true } => MonsterClass.SubBoss,
                { IsBoss: true } when request.EncounterType == EncounterType.SubBoss =>
                    MonsterClass.SubBoss,
                { IsBoss: true } => MonsterClass.Boss,
                _ => MonsterClass.Ordinary,
            };
            if (
                !definitionsByClass.TryGetValue(
                    monsterClass,
                    out IReadOnlyList<MonsterDefinition>? definitions
                )
            )
            {
                definitions = await monsterDefinitionRepository.GetByClassAsync(
                    monsterClass,
                    cancellationToken
                );
                if (definitions.Count == 0)
                {
                    throw new InvalidCombatEncounterException(
                        $"no monster definition is configured for the '{monsterClass}' class."
                    );
                }

                definitionsByClass[monsterClass] = definitions;
            }

            MonsterDefinition definition = MonsterFighterFactory.Pick(
                definitions,
                monster.ElementId
            );
            monsters.Add(
                MonsterFighterFactory.Create(
                    definition,
                    monster.ElementId,
                    monster.IsBoss,
                    request.Floor,
                    request.DungeonLevel - 1,
                    request.Participants.Count,
                    monsterOptions.Value
                )
            );
        }

        return monsters;
    }

    private bool LogInitializationFailure(Exception exception, Guid heroId)
    {
        if (exception is not OperationCanceledException)
        {
            logger.Error(
                exception,
                "Combat creation failed: hero {HeroId} could not be initialized.",
                heroId
            );
        }

        return false;
    }

    private async Task<Fighter> InitializeHeroAsync(
        EncounterParticipant participant,
        Guid runId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Fighter hero = await heroFighterInitializer.InitializeAsync(
                participant.HeroId,
                runId,
                participant.CurrentHp,
                participant.CurrentMana,
                cancellationToken
            );
            hero.AssignOwner(participant.PlayerId);
            return hero;
        }
        catch (Exception exception) when (LogInitializationFailure(exception, participant.HeroId))
        {
            throw; // Never reached: the filter only logs, the exception keeps propagating.
        }
    }

    private static void EnsureSameRequest(CombatInstance combat, CreateCombatCommand request)
    {
        HashSet<Guid> requestedMobs = [.. request.Monsters.Select(monster => monster.ElementId)];
        HashSet<Guid> combatMobs =
        [
            .. combat
                .Fighters.Where(fighter => fighter.Type == FighterType.Monster)
                .Select(fighter => fighter.ExternalId),
        ];

        bool isSameRequest =
            combat.SessionId == request.SessionId
            && combat.EncounterId == request.EncounterId
            && combat.EncounterType == request.EncounterType
            && combat.RunId == request.RunId
            && requestedMobs.SetEquals(combatMobs);

        if (!isSameRequest)
        {
            throw new IdempotencyKeyReuseException(request.CommandId);
        }
    }
}
