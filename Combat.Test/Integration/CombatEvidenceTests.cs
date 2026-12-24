using System.Text.Json;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Exceptions;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using Combat.Infrastructure.Messaging;
using Combat.Infrastructure.Messaging.Evidence;
using Combat.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Google.Protobuf.WellKnownTypes;
using Reward.Contracts.Events.V1;

namespace Combat.Test.Integration;

public sealed partial class CombatProofTests
{
    private sealed class Dice(bool dodge = false) : IDice
    {
        public int Between(int low, int high) =>
            (low, high) switch
            {
                (1, 100) => dodge ? 1 : 50,
                (85, 115) => 100,
                _ => low,
            };
    }

    [Fact]
    public async Task Evidence_CapturesEffectsAcrossReloadAndClosesEachStreamExactlyOnce()
    {
        var (fight, accepted, reward) = await PlayAsync();
        (await StoreAsync(accepted)).Should().BeTrue();
        (await ProofAsync()).EvidencePayload.Should().BeNull();
        (await StoreAsync(reward)).Should().BeTrue();
        var proof = await ProofAsync();
        var envelope = GameEventEnvelope.Parser.ParseFrom(proof.EvidencePayload);
        envelope.EventType.Should().Be("combat.evidence-batch");
        envelope.CausationId.Should().Be(proof.MessageId.ToString());
        var batch = envelope.EvidenceBatch;
        batch.HeroId.Should().Be(accepted.Participants.Single().HeroId);
        batch.CombatId.Should().Be(fight.CombatId.ToString());
        using var json = JsonDocument.Parse(batch.RecordsJson);
        var rows = json
            .RootElement.EnumerateArray()
            .ToLookup(e => e.GetProperty("event").GetString()!);
        var start = rows["C01"].Single();
        start.GetProperty("room_key").GetString().Should().Be("f2/corridor");
        start.GetProperty("room_id").GetGuid().Should().NotBeEmpty();
        var fighters = start.GetProperty("fighters").EnumerateArray().ToArray();
        fighters
            .Select(f => f.GetProperty("fighter_id").GetGuid())
            .Should()
            .OnlyHaveUniqueItems()
            .And.HaveCount(4);
        fighters
            .Skip(1)
            .Select(f => f.GetProperty("monster_type_id").GetGuid())
            .Distinct()
            .Should()
            .ContainSingle();
        fighters[0].GetProperty("hp_start").GetInt32().Should().Be(95);

        var actions = rows["C07"].ToArray();
        actions.Should().HaveCount(fight.Turn);
        actions.Count(a => a.GetProperty("origin").GetString() == "timeout").Should().Be(1);
        rows["C09"]
            .Select(e => e.GetProperty("resolution").GetString())
            .Should()
            .Equal("action", "timeout", "pass", "action", "action", "action", "action");
        rows["C09"].ElementAt(1).TryGetProperty("command_received_at", out _).Should().BeFalse();
        var firstTurn = rows["C09"].First();
        (
            firstTurn.GetProperty("ended_at").GetDateTimeOffset()
            - firstTurn.GetProperty("command_received_at").GetDateTimeOffset()
        )
            .Should()
            .Be(TimeSpan.FromMilliseconds(500));
        var item = rows["C04"].Single();
        item.GetProperty("use_id")
            .GetGuid()
            .Should()
            .Be(actions[0].GetProperty("command_id").GetGuid());
        item.GetProperty("quantity").GetInt32().Should().Be(1);
        item.GetProperty("item_definition_id").GetGuid().Should().NotBeEmpty();

        var effects = rows["C08"].ToArray();
        var heal = effects[0];
        heal.GetProperty("heal_potential").GetInt32().Should().Be(20);
        heal.GetProperty("amount").GetInt32().Should().Be(5);
        heal.GetProperty("hp_before").GetInt32().Should().Be(95);
        heal.GetProperty("hp_after").GetInt32().Should().Be(100);
        var ticks = effects
            .Where(e => e.GetProperty("source_kind").GetString() == "periodic")
            .ToArray();
        ticks.Should().HaveCount(2);
        foreach (var tick in ticks)
        {
            tick.GetProperty("action_seq").GetInt32().Should().Be(1);
            tick.GetProperty("source_effect_seq").GetInt32().Should().Be(3);
        }
        effects.Count(e => e.GetProperty("caused_ko").GetBoolean()).Should().Be(3);
        effects.Any(e => e.GetProperty("resolution").GetString() == "dodged").Should().BeTrue();
        effects.Any(e => e.GetProperty("defending").GetBoolean()).Should().BeTrue();
        var area = rows["C02"]
            .Single(e => e.GetProperty("target_mode").GetString() == "all_enemies");
        area.GetProperty("targets").GetArrayLength().Should().Be(3);
        area.GetProperty("mana_spent").GetInt32().Should().Be(10);
        actions.Sum(a => a.GetProperty("mana_spent").GetInt32()).Should().Be(15);

        var close = rows["C10"].Single();
        close.GetProperty("complete").GetBoolean().Should().BeTrue();
        foreach (
            var (stream, kind) in new[]
            {
                ("C01", "start"),
                ("C02", "skill"),
                ("C04", "item_use"),
                ("C07", "action"),
                ("C08", "effect"),
                ("C09", "turn"),
            }
        )
        {
            var count = close.GetProperty(kind + "_count").GetInt32();
            rows[stream]
                .Select(e => e.GetProperty("stream_seq").GetInt32())
                .Should()
                .Equal(Enumerable.Range(1, count));
            close.GetProperty("last_" + kind + "_seq").GetInt32().Should().Be(count);
        }
        (await StoreAsync(accepted)).Should().BeTrue();
        (await ProofAsync()).EvidencePayload.Should().Equal(proof.EvidencePayload);
    }

    [Fact]
    public async Task LossWithoutAHeroTurn_ConfirmsZeroSkillsAndItems()
    {
        var (_, accepted, _) = await PlayAsync(instantLoss: true);
        (await StoreAsync(accepted)).Should().BeTrue();
        var envelope = GameEventEnvelope.Parser.ParseFrom((await ProofAsync()).EvidencePayload);
        using var json = JsonDocument.Parse(envelope.EvidenceBatch.RecordsJson);
        var rows = json
            .RootElement.EnumerateArray()
            .ToLookup(e => e.GetProperty("event").GetString()!);
        rows["C01"].Single().GetProperty("room_key").GetString().Should().Be("f2/r0");
        var close = rows["C10"].Single();
        close.GetProperty("complete").GetBoolean().Should().BeTrue();
        close.GetProperty("action_count").GetInt32().Should().Be(1);
        foreach (var kind in new[] { "skill", "item_use", "turn" })
        {
            close.GetProperty(kind + "_count").GetInt32().Should().Be(0);
            close.GetProperty("first_" + kind + "_seq").GetInt32().Should().Be(0);
            close.GetProperty("last_" + kind + "_seq").GetInt32().Should().Be(0);
        }
        var blow = rows["C08"].Single();
        blow.GetProperty("critical").GetBoolean().Should().BeTrue();
        blow.GetProperty("caused_ko").GetBoolean().Should().BeTrue();
        blow.GetProperty("amount").GetInt32().Should().Be(95);
        blow.GetProperty("target_hero_id")
            .GetString()
            .Should()
            .Be(accepted.Participants.Single().HeroId);
        blow.TryGetProperty("hero_id", out _).Should().BeFalse();
    }

    [Fact]
    public async Task TickWithoutSource_LeavesCoverageIncompleteAndNeverInheritsAnotherAction()
    {
        var (_, accepted, reward) = await PlayAsync(orphanedTick: true);
        (await StoreAsync(accepted)).Should().BeTrue();
        (await StoreAsync(reward)).Should().BeTrue();
        var envelope = GameEventEnvelope.Parser.ParseFrom((await ProofAsync()).EvidencePayload);
        using var json = JsonDocument.Parse(envelope.EvidenceBatch.RecordsJson);
        var closure = json
            .RootElement.EnumerateArray()
            .Single(row => row.GetProperty("event").GetString() == "C10");
        closure.GetProperty("complete").GetBoolean().Should().BeFalse();
    }

    private async Task<(CombatInstance, CombatResolved, CombatRewardsConfirmed)> PlayAsync(
        bool instantLoss = false,
        bool orphanedTick = false
    )
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1770000000);
        var dice = new Dice();
        var potion = new FighterItem(
            Guid.NewGuid(),
            "Potion",
            "flask",
            1,
            [
                new ItemEffect(ItemEffectKind.RestoreHp, false, 20, 0),
                new ItemEffect(ItemEffectKind.RestoreMana, false, 10, 0),
                new ItemEffect(ItemEffectKind.RegenHp, false, 3, 2),
                new ItemEffect(ItemEffectKind.BuffDefense, false, 2, 2),
                new ItemEffect(ItemEffectKind.BuffAttack, false, 2, 2),
            ]
        )
        {
            DefinitionId = Guid.NewGuid(),
        };
        var hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Hero",
            2,
            new FighterInitialState(
                95,
                100,
                35,
                40,
                new FighterStats(100, 0, 10),
                [
                    new FighterAbility("burst", "Burst", 10, "AllEnemies", 100),
                    new FighterAbility("mend", "Mend", 5, "SingleAlly", 20),
                    new FighterAbility("shield", "Shield", 0, "Self", 0),
                ],
                [potion]
            )
            {
                Effects = orphanedTick
                    ?
                    [
                        new FighterEffect(
                            Guid.NewGuid(),
                            "Unknown origin",
                            FighterEffectKind.Buff,
                            1,
                            new ItemEffect(ItemEffectKind.RegenHp, false, 1, 1)
                        ),
                    ]
                    : [],
            },
            false,
            FighterVisual.Hero("warrior", 1, "bob", 1)
        );
        hero.AssignOwner(Guid.NewGuid());
        var definition = Guid.NewGuid();
        var monsters = Enumerable
            .Range(0, 3)
            .Select(_ =>
                Fighter.CreateMonster(
                    Guid.NewGuid(),
                    "Wolf",
                    2,
                    new FighterInitialState(
                        20,
                        20,
                        0,
                        0,
                        new FighterStats(instantLoss ? 200 : 2, 0, instantLoss ? 20 : 5),
                        [],
                        []
                    )
                    {
                        MonsterDefinitionId = definition,
                        MonsterClass = MonsterClass.Ordinary,
                        CriticalChance = instantLoss ? 100 : 0,
                    },
                    FighterVisual.Monster("wolf", false)
                )
            )
            .ToList();
        var fight = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Enemy,
            [hero, .. monsters],
            now,
            new CombatContext(
                Guid.NewGuid(),
                2,
                0,
                [Guid.NewGuid()],
                instantLoss ? null : "f2/corridor"
            )
        );
        fight.Start(dice, now, 30);
        if (!instantLoss)
        {
            var refused = new FightAction(
                Guid.NewGuid(),
                hero.FighterId,
                FightActionType.Attack,
                Guid.NewGuid()
            );
            Assert.Throws<FightRuleViolationException>(() => fight.Submit(refused, dice, now));
            var use = new FightAction(
                Guid.NewGuid(),
                hero.FighterId,
                FightActionType.Item,
                ItemId: potion.ItemId
            );
            use = use with { ReceivedAt = now.AddMilliseconds(500) };
            fight.Submit(use, dice, now.AddSeconds(1), 0);
            fight.Submit(use, dice, now.AddSeconds(2), 0);
        }
        await using (var first = Context())
        {
            await new CombatInstanceRepository(first).AddAsync(fight, token);
            await first.SaveChangesAsync(token);
        }
        if (!instantLoss)
        {
            await using var reloaded = Context();
            var repository = new CombatInstanceRepository(reloaded);
            fight = (await repository.GetByIdAsync(fight.CombatId, token))!;
            fight.ApplyExpiredTurns(dice, now.AddSeconds(31));
            fight.Submit(
                new FightAction(Guid.NewGuid(), hero.FighterId, FightActionType.Pass),
                dice,
                now.AddSeconds(32)
            );
            fight.Submit(
                new FightAction(
                    Guid.NewGuid(),
                    hero.FighterId,
                    FightActionType.Attack,
                    monsters[0].FighterId
                ),
                new Dice(true),
                now.AddSeconds(33)
            );
            fight.Submit(
                new FightAction(
                    Guid.NewGuid(),
                    hero.FighterId,
                    FightActionType.Ability,
                    hero.FighterId,
                    "mend"
                ),
                dice,
                now.AddSeconds(34)
            );
            fight.Submit(
                new FightAction(
                    Guid.NewGuid(),
                    hero.FighterId,
                    FightActionType.Ability,
                    AbilityCode: "shield"
                ),
                dice,
                now.AddSeconds(35)
            );
            fight.Submit(
                new FightAction(
                    Guid.NewGuid(),
                    hero.FighterId,
                    FightActionType.Ability,
                    AbilityCode: "burst"
                ),
                dice,
                now.AddSeconds(36)
            );
            await repository.UpdateAsync(fight, token);
            await reloaded.SaveChangesAsync(token);
        }
        var end = Timestamp.FromDateTimeOffset(fight.EndedAt!.Value);
        var accepted = new CombatResolved
        {
            MessageId = Guid.NewGuid().ToString(),
            CombatId = fight.CombatId.ToString(),
            GameSessionId = fight.SessionId.ToString(),
            EncounterId = fight.EncounterId.ToString(),
            RunId = fight.RunId.ToString(),
            Floor = 2,
            DungeonLevel = 1,
            PartySize = 1,
            ResolutionSeq = 1,
            TimeOrigin = "combat",
            CombatEndedAt = end,
            OccurredAt = end,
            Won = !instantLoss,
            Participants =
            {
                new AcceptedHero
                {
                    PlayerId = hero.OwnerPlayerId.ToString(),
                    HeroId = hero.ExternalId.ToString(),
                    StateKnown = true,
                    KnockedOut = instantLoss,
                },
            },
        };
        var reward = new CombatRewardsConfirmed
        {
            RewardsConfirmationId = Guid.NewGuid().ToString(),
            CombatId = accepted.CombatId,
            RunId = accepted.RunId,
            DungeonAcceptanceId = accepted.MessageId,
            ConfirmedAt = end,
            Status = CombatRewardStatus.RollRecorded,
            Revision = 1,
        };
        return (fight, accepted, reward);
    }
}
