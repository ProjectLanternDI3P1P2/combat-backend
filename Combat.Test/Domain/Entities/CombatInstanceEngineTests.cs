using Combat.Application.Models.HeroCombat;
using Combat.Application.Services;
using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Exceptions;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using FluentAssertions;

namespace Combat.Test.Domain.Entities;

/// <summary>Turn engine of a combat (rules ported from the fight loop).</summary>
public sealed class CombatInstanceEngineTests
{
    private const int TurnSeconds = 30;
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    // Always the middle of the range: no variance, first target, no miss, no critical.
    private readonly IDice _dice = new MiddleDice();

    [Fact]
    public void Start_FasterHero_WaitsForTheHeroWithADeadline()
    {
        Fighter hero = Hero(speed: 20);
        CombatInstance combat = Start([hero], [Monster(speed: 5)]);

        combat.Status.Should().Be(CombatStatus.Active);
        combat.ActiveFighterId.Should().Be(hero.FighterId);
        combat.TurnDeadline.Should().Be(Now.AddSeconds(TurnSeconds));
        combat.Events.Should().ContainSingle(e => e.Type == FightEventType.TurnStarted);
    }

    [Fact]
    public void Start_FasterMonster_PlaysBeforeTheHero()
    {
        Fighter hero = Hero(speed: 5);
        CombatInstance combat = Start([hero], [Monster(speed: 20, attack: 50)]);

        combat.ActiveFighterId.Should().Be(hero.FighterId);
        hero.CurrentHp.Should().BeLessThan(hero.MaxHp);
        combat
            .Events.Select(e => e.Type)
            .Should()
            .ContainInOrder(
                FightEventType.TurnStarted,
                FightEventType.Attacked,
                FightEventType.Damaged,
                FightEventType.TurnStarted
            );
    }

    [Fact]
    public void Attack_KnocksOutTheLastMonster_WinsAndWaitsForTheReport()
    {
        Fighter hero = Hero(attack: 500);
        Fighter monster = Monster();
        CombatInstance combat = Start([hero], [monster]);

        IReadOnlyList<FightEvent> events = combat.Submit(
            Action(hero, FightActionType.Attack, monster.FighterId),
            _dice,
            Now
        );

        combat.Status.Should().Be(CombatStatus.Completed);
        combat.Result.Should().Be(CombatResult.Victory);
        combat.ActiveFighterId.Should().BeNull();
        combat.TurnDeadline.Should().BeNull();
        combat.EndedAt.Should().Be(Now);
        combat.IsResultReportPending.Should().BeTrue();
        monster.IsKnockedOut.Should().BeTrue();
        events.Select(e => e.Type).Should().EndWith(FightEventType.Victory);
    }

    [Fact]
    public void Attack_MonsterStillStanding_MonsterStrikesBackThenHeroPlaysAgain()
    {
        Fighter hero = Hero();
        Fighter monster = Monster(hp: 500);
        CombatInstance combat = Start([hero], [monster]);

        combat.Submit(Action(hero, FightActionType.Attack, monster.FighterId), _dice, Now);

        combat.ActiveFighterId.Should().Be(hero.FighterId);
        monster.CurrentHp.Should().BeLessThan(monster.MaxHp);
        hero.CurrentHp.Should().BeLessThan(hero.MaxHp);
        combat.Round.Should().Be(2);
    }

    [Fact]
    public void Submit_NotTheActorsTurn_IsRefusedAndChangesNothing()
    {
        Fighter hero = Hero();
        Fighter monster = Monster();
        CombatInstance combat = Start([hero], [monster]);
        int eventCount = combat.Events.Count;

        Action act = () =>
            combat.Submit(Action(monster, FightActionType.Attack, hero.FighterId), _dice, Now);

        act.Should().Throw<FightRuleViolationException>();
        combat.Events.Should().HaveCount(eventCount);
        monster.CurrentHp.Should().Be(monster.MaxHp);
    }

    [Fact]
    public void Submit_SameCommandTwice_IsAppliedOnceAndReplaysTheSameEvents()
    {
        Fighter hero = Hero();
        Fighter monster = Monster(hp: 500);
        CombatInstance combat = Start([hero], [monster]);
        FightAction action = Action(hero, FightActionType.Attack, monster.FighterId);

        IReadOnlyList<FightEvent> first = combat.Submit(action, _dice, Now);
        int hpAfterFirst = monster.CurrentHp;
        IReadOnlyList<FightEvent> replay = combat.Submit(action, _dice, Now);

        replay.Should().Equal(first);
        monster.CurrentHp.Should().Be(hpAfterFirst);
    }

    [Fact]
    public void Ability_NotEnoughMana_IsRefused()
    {
        Fighter hero = Hero(mana: 5);
        Fighter monster = Monster();
        CombatInstance combat = Start([hero], [monster]);

        Action act = () =>
            combat.Submit(
                Action(hero, FightActionType.Ability, monster.FighterId, "fireball"),
                _dice,
                Now
            );

        act.Should().Throw<FightRuleViolationException>().Which.Reason.Should().Contain("mana");
    }

    [Fact]
    public void Ability_SingleEnemy_SpendsManaAndHitsHarderThanAnAttack()
    {
        Fighter hero = Hero();
        Fighter first = Monster(hp: 500);
        Fighter second = Monster(hp: 500);
        CombatInstance combat = Start([hero], [first, second]);

        combat.Submit(Action(hero, FightActionType.Attack, first.FighterId), _dice, Now);
        combat.Submit(
            Action(hero, FightActionType.Ability, second.FighterId, "fireball"),
            _dice,
            Now
        );

        hero.CurrentMana.Should().Be(40);
        (second.MaxHp - second.CurrentHp).Should().BeGreaterThan(first.MaxHp - first.CurrentHp);
    }

    [Fact]
    public void Defend_HalvesTheNextHit()
    {
        Fighter guarded = Hero(speed: 20);
        Fighter exposed = Hero(speed: 20);
        CombatInstance defending = Start([guarded], [Monster(hp: 500, attack: 40)]);
        CombatInstance passive = Start([exposed], [Monster(hp: 500, attack: 40)]);

        defending.Submit(Action(guarded, FightActionType.Defend), _dice, Now);
        passive.Submit(Action(exposed, FightActionType.Pass), _dice, Now);

        (guarded.MaxHp - guarded.CurrentHp).Should().BeLessThan(exposed.MaxHp - exposed.CurrentHp);
    }

    [Fact]
    public void Defend_IsNeverMissed()
    {
        // The lowest roll: every blow that can miss does.
        var dice = new MiddleDice(percentRoll: 1);
        Fighter hero = Hero(speed: 20);
        CombatInstance combat = Start([hero], [Monster(hp: 500)], dice: dice);

        IReadOnlyList<FightEvent> events = combat.Submit(
            Action(hero, FightActionType.Defend),
            dice,
            Now
        );

        events.Should().NotContain(e => e.Type == FightEventType.Missed);
        events.Should().Contain(e => e.Type == FightEventType.Damaged);
    }

    [Fact]
    public void LastHeroKnockedOut_LosesTheCombat()
    {
        Fighter hero = Hero(hp: 5, speed: 20);
        CombatInstance combat = Start([hero], [Monster(hp: 500, attack: 200)]);

        combat.Submit(Action(hero, FightActionType.Pass), _dice, Now);

        combat.Status.Should().Be(CombatStatus.Completed);
        combat.Result.Should().Be(CombatResult.Defeat);
        hero.IsKnockedOut.Should().BeTrue();
    }

    [Fact]
    public void Item_IsRefusedWhileItemsAreOutOfScope()
    {
        Fighter hero = Hero();
        CombatInstance combat = Start([hero], [Monster()]);

        Action act = () => combat.Submit(Action(hero, FightActionType.Item), _dice, Now);

        act.Should().Throw<FightRuleViolationException>();
    }

    [Fact]
    public void Pass_RecordsItAndLetsTheMonstersPlay()
    {
        Fighter hero = Hero(speed: 20);
        CombatInstance combat = Start([hero], [Monster(hp: 500)]);

        IReadOnlyList<FightEvent> events = combat.Submit(
            Action(hero, FightActionType.Pass),
            _dice,
            Now
        );

        events.Select(e => e.Type).Should().StartWith(FightEventType.Passed);
        events.Select(e => e.Type).Should().Contain(FightEventType.Attacked);
        combat.ActiveFighterId.Should().Be(hero.FighterId);
    }

    [Fact]
    public void ApplyExpiredTurns_BeforeTheDeadline_ChangesNothing()
    {
        CombatInstance combat = Start([Hero(speed: 20)], [Monster()]);

        combat.ApplyExpiredTurns(_dice, Now.AddSeconds(TurnSeconds - 1)).Should().BeEmpty();
    }

    [Fact]
    public void ApplyExpiredTurns_AfterTheDeadline_PassesTheTurnFromTheDeadline()
    {
        Fighter hero = Hero(speed: 20);
        CombatInstance combat = Start([hero], [Monster(hp: 500)]);

        IReadOnlyList<FightEvent> events = combat.ApplyExpiredTurns(
            _dice,
            Now.AddSeconds(TurnSeconds + 5)
        );

        events.Select(e => e.Type).Should().StartWith(FightEventType.TurnTimedOut);
        combat.ActiveFighterId.Should().Be(hero.FighterId);
        // The hero let a turn pass: its next one is half as long.
        combat.TurnDeadline.Should().Be(Now.AddSeconds(TurnSeconds + (TurnSeconds / 2)));
    }

    [Fact]
    public void ApplyExpiredTurns_ARunOfMissedTurns_HalvesEachTimeDownToTenSeconds()
    {
        Fighter hero = Hero(speed: 20);
        CombatInstance combat = Start([hero], [Monster(hp: 5000)], turnSeconds: 60);
        List<int?> lengths = [combat.CurrentTurnDurationSeconds];

        for (int missed = 0; missed < 5; missed++)
        {
            combat.ApplyExpiredTurns(_dice, combat.TurnDeadline!.Value);
            lengths.Add(combat.CurrentTurnDurationSeconds);
        }

        lengths.Should().Equal(60, 30, 15, 10, 10, 10);
        hero.ConsecutiveTimeouts.Should().Be(5);
    }

    [Fact]
    public void Submit_AnActionPutsTheTurnLengthBack()
    {
        Fighter hero = Hero(speed: 20);
        CombatInstance combat = Start([hero], [Monster(hp: 5000)], turnSeconds: 60);
        combat.ApplyExpiredTurns(_dice, combat.TurnDeadline!.Value);
        combat.ApplyExpiredTurns(_dice, combat.TurnDeadline!.Value);
        combat.CurrentTurnDurationSeconds.Should().Be(15);

        combat.Submit(
            new FightAction(Guid.NewGuid(), hero.FighterId, FightActionType.Pass, null, null),
            _dice,
            combat.TurnDeadline!.Value.AddSeconds(-1)
        );

        hero.ConsecutiveTimeouts.Should().Be(0);
        combat.CurrentTurnDurationSeconds.Should().Be(60);
    }

    [Fact]
    public void ApplyExpiredTurns_OnlyTheHeroWhoMissedGetsAShorterTurn()
    {
        Fighter slacker = Hero(speed: 20);
        Fighter player = Hero(speed: 10);
        CombatInstance combat = Start(
            [slacker, player],
            [Monster(hp: 5000, speed: 1)],
            turnSeconds: 60
        );

        combat.ApplyExpiredTurns(_dice, combat.TurnDeadline!.Value);

        combat.ActiveFighterId.Should().Be(player.FighterId);
        combat.CurrentTurnDurationSeconds.Should().Be(60, "the other hero has missed nothing");
        slacker.ConsecutiveTimeouts.Should().Be(1);
        player.ConsecutiveTimeouts.Should().Be(0);
    }

    [Fact]
    public void CurrentTurnDuration_NeverExceedsTheBaseNorGoesBelowItWhenTheBaseIsShort()
    {
        Fighter hero = Hero(speed: 20);
        CombatInstance combat = Start([hero], [Monster(hp: 5000)], turnSeconds: 5);

        combat.ApplyExpiredTurns(_dice, combat.TurnDeadline!.Value);

        combat.CurrentTurnDurationSeconds.Should().Be(5);
    }

    [Fact]
    public void Submit_AfterTheDeadline_IsRefused()
    {
        Fighter hero = Hero(speed: 20);
        Fighter monster = Monster();
        CombatInstance combat = Start([hero], [monster]);

        Action act = () =>
            combat.Submit(
                Action(hero, FightActionType.Attack, monster.FighterId),
                _dice,
                Now.AddSeconds(TurnSeconds)
            );

        act.Should().Throw<FightRuleViolationException>();
    }

    [Fact]
    public void MarkResultReported_BeforeTheEnd_IsRefused()
    {
        CombatInstance combat = Start([Hero()], [Monster()]);

        Action act = () => combat.MarkResultReported(Now);

        act.Should().Throw<FightRuleViolationException>();
    }

    [Fact]
    public void MarkResultReported_Twice_KeepsTheFirstAcknowledgement()
    {
        Fighter hero = Hero(attack: 500);
        Fighter monster = Monster();
        CombatInstance combat = Start([hero], [monster]);
        combat.Submit(Action(hero, FightActionType.Attack, monster.FighterId), _dice, Now);

        combat.MarkResultReported(Now);
        combat.MarkResultReported(Now.AddMinutes(1));

        combat.ResultReportedAt.Should().Be(Now);
        combat.IsResultReportPending.Should().BeFalse();
    }

    [Fact]
    public void Rehydrate_FromItsProgress_ContinuesAndReplaysProcessedCommands()
    {
        Fighter hero = Hero();
        Fighter monster = Monster(hp: 500);
        CombatInstance combat = Start([hero], [monster]);
        FightAction action = Action(hero, FightActionType.Attack, monster.FighterId);
        IReadOnlyList<FightEvent> first = combat.Submit(action, _dice, Now);

        CombatInstance reloaded = CombatInstance.Rehydrate(
            combat.CombatId,
            combat.SessionId,
            combat.EncounterId,
            combat.CommandId,
            combat.EncounterType,
            combat.Status,
            combat.StartedAt,
            combat.Fighters,
            new CombatProgress(
                new CombatContext(combat.RunId, combat.Floor, combat.RoomId),
                combat.Result,
                combat.Round,
                combat.Turn,
                combat.RoundIndex,
                combat.RoundOrder,
                combat.ActiveFighterId,
                combat.TurnDeadline,
                combat.TurnDurationSeconds,
                combat.EndedAt,
                combat.ResultReportedAt,
                combat.Events,
                combat.ProcessedCommands
            )
        );

        reloaded.Submit(action, _dice, Now).Should().Equal(first);
        reloaded.ActiveFighterId.Should().Be(hero.FighterId);
        reloaded.RunId.Should().Be(combat.RunId);
    }

    [Fact]
    public void Potion_OnlyHealsOwnerAndReplaysOnce()
    {
        var potion = new FighterItem(
            Guid.NewGuid(),
            "Potion",
            "POTION",
            2,
            [new ItemEffect(ItemEffectKind.RestoreHp, true, 25, 0)]
        );
        Fighter owner = Hero(hp: 40, speed: 20, items: [potion]);
        Fighter ally = Hero();
        CombatInstance combat = Start([owner, ally], [Monster()]);
        var action = Action(owner, FightActionType.Item, owner.FighterId) with
        {
            ItemId = potion.ItemId,
        };
        Action misuse = () =>
            combat.ValidateConsumableUse(action with { TargetId = ally.FighterId }, Now);
        misuse.Should().Throw<Combat.Domain.Exceptions.FightRuleViolationException>();
        var events = combat.Submit(action, _dice, Now, remainingQuantity: 1);
        combat.Submit(action, _dice, Now).Should().Equal(events);
        owner.CurrentHp.Should().Be(65);
        owner.Items.Single().Quantity.Should().Be(1);
    }

    [Fact]
    public void Potion_RestoresManaUpToMaximumAndUsesRewardsQuantity()
    {
        var potion = new FighterItem(
            Guid.NewGuid(),
            "Mana potion",
            "POTION",
            3,
            [new ItemEffect(ItemEffectKind.RestoreMana, false, 20, 0)]
        );
        Fighter hero = Hero(mana: 45, speed: 20, items: [potion]);
        CombatInstance combat = Start([hero, Hero()], [Monster()]);
        var action = Action(hero, FightActionType.Item) with { ItemId = potion.ItemId };

        var events = combat.Submit(action, _dice, Now, remainingQuantity: 0);

        hero.CurrentMana.Should().Be(50);
        hero.Items.Single().Quantity.Should().Be(0);
        events
            .Should()
            .ContainSingle(e =>
                e.Type == FightEventType.ManaRestored
                && e.TargetId == hero.FighterId
                && e.Amount == 5
            );
    }

    [Fact]
    public void Potion_RegeneratesAtTheStartOfItsOwnersTurnsAndExpires()
    {
        var potion = new FighterItem(
            Guid.NewGuid(),
            "Regeneration potion",
            "POTION",
            1,
            [new ItemEffect(ItemEffectKind.RegenHp, false, 7, 2)]
        );
        Fighter hero = Hero(hp: 40, speed: 20, items: [potion]);
        Fighter ally = Hero(attack: 1, speed: 10);
        CombatInstance combat = Start([hero, ally], [Monster(hp: 500, attack: 1)]);
        var events = combat.Submit(
            Action(hero, FightActionType.Item) with
            {
                ItemId = potion.ItemId,
            },
            _dice,
            Now,
            remainingQuantity: 0
        );

        hero.CurrentHp.Should().Be(40);
        events.Should().NotContain(e => e.Type == FightEventType.Healed);
        hero.Effects.Single().RemainingTurns.Should().Be(2);

        for (int turnsLeft = 1; turnsLeft >= 0; turnsLeft--)
        {
            events = combat.Submit(Action(ally, FightActionType.Defend), _dice, Now);
            events
                .Should()
                .ContainSingle(e =>
                    e.Type == FightEventType.Healed && e.TargetId == hero.FighterId && e.Amount == 7
                );
            hero.Effects.Sum(effect => effect.RemainingTurns).Should().Be(turnsLeft);
            combat.Submit(Action(hero, FightActionType.Defend), _dice, Now);
        }

        hero.Effects.Should().BeEmpty();
        combat
            .Submit(Action(ally, FightActionType.Defend), _dice, Now)
            .Should()
            .NotContain(e => e.Type == FightEventType.Healed);
    }

    [Theory]
    [InlineData(ItemEffectKind.BuffAttack)]
    [InlineData(ItemEffectKind.BuffDefense)]
    public void Potion_BuffLastsThroughTheNextHeroTurn(ItemEffectKind kind)
    {
        var potion = new FighterItem(
            Guid.NewGuid(),
            "Stat potion",
            "POTION",
            1,
            [new ItemEffect(kind, true, 50, 1)]
        );
        Fighter hero = Hero(speed: 20, items: [potion]);
        CombatInstance combat = Start([hero], [Monster(hp: 500)]);

        combat.Submit(
            Action(hero, FightActionType.Item) with
            {
                ItemId = potion.ItemId,
            },
            _dice,
            Now,
            remainingQuantity: 0
        );

        hero.Effects.Single().RemainingTurns.Should().Be(1);
        hero.EffectiveStat(kind, 20).Should().Be(30);
        combat.Submit(Action(hero, FightActionType.Defend), _dice, Now);
        hero.Effects.Should().BeEmpty();
        hero.EffectiveStat(kind, 20).Should().Be(20);
    }

    [Fact]
    public void Potion_OnAnEquippedHero_BoostsTheEquippedAttackThenGivesItBack()
    {
        Fighter hero = HeroWithASwordAndAStrengthVial();
        Fighter monster = Monster(hp: 5000, attack: 1);
        CombatInstance combat = Start([hero], [monster]);
        // 18 from Player, (18 + 20 + 3) x 1.10 with the sword, then 45 x 1.20 with the vial.
        const int equipped = 45;
        const int boosted = 54;
        Strike().Should().Be(DamageOf(equipped));

        combat.Submit(
            Action(hero, FightActionType.Item) with
            {
                ItemId = hero.Items.Single().ItemId,
            },
            _dice,
            Now,
            remainingQuantity: 0
        );

        int[] strikes = [Strike(), Strike(), Strike(), Strike()];

        strikes
            .Should()
            .Equal(DamageOf(boosted), DamageOf(boosted), DamageOf(boosted), DamageOf(equipped));
        hero.Effects.Should().BeEmpty();
        hero.Stats.Attack.Should().Be(equipped, "a potion never changes the stats themselves");
        hero.InitialState.BaseStats.Attack.Should().Be(18);

        int Strike() =>
            combat
                .Submit(Action(hero, FightActionType.Attack, monster.FighterId), _dice, Now)
                .Single(e => e.Type == FightEventType.Damaged && e.ActorId == hero.FighterId)
                .Amount;

        int DamageOf(int attack) =>
            CombatInstance.CalculateDamage(attack, monster.Stats.Defense, 100, _dice);
    }

    [Fact]
    public void Potion_RequiresAnUnexpiredTurnAndConfirmationFromRewards()
    {
        var potion = new FighterItem(
            Guid.NewGuid(),
            "Potion",
            "POTION",
            2,
            [new ItemEffect(ItemEffectKind.RestoreHp, false, 10, 0)]
        );
        Fighter hero = Hero(hp: 40, speed: 20, items: [potion]);
        CombatInstance combat = Start([hero], [Monster()]);
        var action = Action(hero, FightActionType.Item) with { ItemId = potion.ItemId };

        Action late = () => combat.ValidateConsumableUse(action, Now.AddSeconds(TurnSeconds));
        late.Should().Throw<FightRuleViolationException>().WithMessage("*deadline*");
        Action withoutConfirmation = () => combat.Submit(action, _dice, Now);
        withoutConfirmation.Should().Throw<FightRuleViolationException>().WithMessage("*Rewards*");
        hero.CurrentHp.Should().Be(40);
        hero.Items.Single().Quantity.Should().Be(2);
    }

    [Theory]
    [InlineData(40, 40, true)]
    [InlineData(40, 41, false)]
    public void Strike_ByAMonster_RollsItsOwnCriticalChance(int chance, int roll, bool isCritical)
    {
        Fighter hero = Hero(speed: 20);
        CombatInstance combat = Start([hero], [Monster(hp: 500, criticalChance: chance)]);

        IReadOnlyList<FightEvent> events = combat.Submit(
            Action(hero, FightActionType.Pass),
            new MiddleDice(roll),
            Now
        );

        events
            .Single(e => e.Type == FightEventType.Damaged)
            .IsCritical.Should()
            .Be(isCritical, "a roll of {0} faces a chance of {1} %", roll, chance);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void Strike_ByAHero_KeepsATenPercentCriticalChance(int roll, bool isCritical)
    {
        Fighter hero = Hero(speed: 20);
        Fighter monster = Monster(hp: 500, criticalChance: 40);
        CombatInstance combat = Start([hero], [monster]);

        IReadOnlyList<FightEvent> events = combat.Submit(
            Action(hero, FightActionType.Attack, monster.FighterId),
            new MiddleDice(roll),
            Now
        );

        events
            .Single(e => e.Type == FightEventType.Damaged && e.ActorId == hero.FighterId)
            .IsCritical.Should()
            .Be(isCritical);
    }

    [Theory]
    [InlineData(10, 10, 5)]
    [InlineData(10, 17, 12)]
    [InlineData(12, 10, 3)]
    [InlineData(40, 5, 3)]
    [InlineData(5, 20, 20)]
    [InlineData(5, 60, 20)]
    public void DodgeChanceOf_StandingMonster_IsTheChanceTheStrikeRolls(
        int heroSpeed,
        int monsterSpeed,
        int expected
    )
    {
        StrikeMisses(roll: expected).Should().BeTrue();
        StrikeMisses(roll: expected + 1).Should().BeFalse();

        bool StrikeMisses(int roll)
        {
            Fighter hero = Hero(speed: heroSpeed);
            Fighter monster = Monster(hp: 500, speed: monsterSpeed);
            CombatInstance combat = Start([hero], [monster]);
            combat.DodgeChanceOf(monster).Should().Be(expected);

            return combat
                .Submit(
                    Action(hero, FightActionType.Attack, monster.FighterId),
                    new MiddleDice(roll),
                    Now
                )
                .Any(e => e.Type == FightEventType.Missed && e.ActorId == hero.FighterId);
        }
    }

    [Theory]
    [InlineData(10, 10, 5)]
    [InlineData(17, 10, 12)]
    [InlineData(10, 12, 3)]
    [InlineData(5, 40, 3)]
    [InlineData(20, 5, 20)]
    [InlineData(60, 5, 20)]
    public void HeroDodgeChanceOf_StandingMonster_IsTheChanceItsStrikeRolls(
        int heroSpeed,
        int monsterSpeed,
        int expected
    )
    {
        MonsterMisses(roll: expected).Should().BeTrue();
        MonsterMisses(roll: expected + 1).Should().BeFalse();

        bool MonsterMisses(int roll)
        {
            Fighter hero = Hero(speed: heroSpeed);
            Fighter monster = Monster(hp: 500, speed: monsterSpeed);
            CombatInstance combat = Start([hero], [monster]);
            combat.ActiveFighterId.Should().Be(hero.FighterId);
            combat.HeroDodgeChanceOf(monster).Should().Be(expected);

            return combat
                .Submit(Action(hero, FightActionType.Pass), new MiddleDice(roll), Now)
                .Any(e => e.Type == FightEventType.Missed && e.ActorId == monster.FighterId);
        }
    }

    [Fact]
    public void DodgeChanceOf_HeroOrKnockedOutMonster_IsNull()
    {
        Fighter hero = Hero(attack: 500);
        Fighter fallen = Monster();
        Fighter standing = Monster();
        CombatInstance combat = Start([hero], [fallen, standing]);

        combat.Submit(Action(hero, FightActionType.Attack, fallen.FighterId), _dice, Now);

        combat.ActiveFighterId.Should().Be(hero.FighterId);
        combat.DodgeChanceOf(hero).Should().BeNull();
        combat.DodgeChanceOf(fallen).Should().BeNull();
        combat.DodgeChanceOf(standing).Should().NotBeNull();
        combat.HeroDodgeChanceOf(hero).Should().BeNull();
        combat.HeroDodgeChanceOf(fallen).Should().BeNull();
        combat.HeroDodgeChanceOf(standing).Should().NotBeNull();
    }

    [Theory]
    [InlineData(40, 2)]
    [InlineData(41, 0)]
    public void Monster_GoesForTheWeakestHeroOnlyWhenTheRollSaysSo(int roll, int expectedHero)
    {
        Fighter[] heroes = [Hero(hp: 100), Hero(hp: 80), Hero(hp: 30)];

        CombatInstance combat = Start(heroes, [Monster(speed: 50)], dice: new MiddleDice(roll));

        combat
            .Events.Single(fightEvent => fightEvent.Type == FightEventType.Attacked)
            .TargetId.Should()
            .Be(heroes[expectedHero].FighterId);
    }

    [Fact]
    public void DodgeChanceOf_NoActiveHero_IsNull()
    {
        Fighter hero = Hero(hp: 5, speed: 20);
        Fighter monster = Monster(attack: 200);
        CombatInstance combat = Start([hero], [monster]);

        combat.Submit(Action(hero, FightActionType.Pass), _dice, Now);

        combat.ActiveFighterId.Should().BeNull();
        monster.IsKnockedOut.Should().BeFalse();
        combat.DodgeChanceOf(monster).Should().BeNull();
        combat.HeroDodgeChanceOf(monster).Should().BeNull();
    }

    [Fact]
    public void EquipmentStrike_ResolvesCritDrainBlockReflectionAndRegenOnce()
    {
        var hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Knight",
            1,
            new FighterInitialState(50, 100, 2, 10, new FighterStats(20, 0, 10), [], [])
            {
                CriticalChance = 75,
                Traits = new CombatTraits
                {
                    CritDamage = 200,
                    LifeSteal = 20,
                    BlockChance = 60,
                    BlockPower = 50,
                    Thorns = 20,
                    HpRegen = 2,
                    ManaRegen = 1,
                },
            },
            false
        );
        var enemy = Monster(hp: 100, attack: 20, defense: 0);
        var fight = Start([hero], [enemy]);
        var action = Action(hero, FightActionType.Attack, enemy.FighterId);
        var events = fight.Submit(action, _dice, Now);
        // 40 dealt, 8 drained and 2 regenerated, then block 10 of 20 and reflect 2.
        (hero.CurrentHp, hero.CurrentMana, enemy.CurrentHp).Should().Be((50, 3, 58));
        events.Should().ContainSingle(x => x.Label == "Block" && x.Amount == 10);
        events.Should().ContainSingle(x => x.Label == "Thorns" && x.Amount == 2);
        fight.Submit(action, _dice, Now).Should().Equal(events);
        (hero.CurrentHp, hero.CurrentMana, enemy.CurrentHp).Should().Be((50, 3, 58));
        fight.History!.Incomplete.Should().BeFalse();
    }

    [Fact]
    public void ArcaneSkill_UsesMagicPowerInsteadOfWeaponAttack()
    {
        var hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Mage",
            1,
            new FighterInitialState(
                100,
                100,
                20,
                20,
                new FighterStats(100, 0, 10),
                [new FighterAbility("mage-bolt", "Bolt", 5, "SingleEnemy", 170)],
                []
            )
            {
                Traits = new CombatTraits { SpellCaster = true, MagicPower = 20 },
            },
            false
        );
        var enemy = Monster(hp: 100, defense: 0);
        var fight = Start([hero], [enemy]);
        fight.Submit(
            Action(hero, FightActionType.Ability, enemy.FighterId, "mage-bolt"),
            _dice,
            Now
        );
        enemy.CurrentHp.Should().Be(66);
        hero.CurrentMana.Should().Be(15);
    }

    [Theory]
    [InlineData(0, 0, 18)]
    [InlineData(60, 0, 20)]
    [InlineData(0, 65, 20)]
    public void MagicalCritical_WeakensForTwoTurns_UnlessResistedOrBlocked(
        int resistance,
        int block,
        int expected
    )
    {
        Fighter hero = Fighter.CreateHero(
            Guid.NewGuid(),
            "Aldric",
            1,
            new FighterInitialState(100, 100, 0, 0, new FighterStats(20, 1, 1), [], [])
            {
                Traits = new CombatTraits
                {
                    StatusResistance = resistance,
                    BlockChance = block,
                    BlockPower = 50,
                },
            },
            false,
            FighterVisual.Hero("warrior", 1, "bob1", 1)
        );
        Fighter enemy = Fighter.CreateMonster(
            Guid.NewGuid(),
            "Crypt Sovereign",
            1,
            new FighterInitialState(100, 100, 0, 0, new FighterStats(10, 1, 20), [], [])
            {
                CriticalChance = 100,
                Traits = new CombatTraits { MagicalWeapon = true },
            },
            FighterVisual.Monster("crypt-sovereign", true)
        );
        Start([hero], [enemy]);
        int Attack() => hero.EffectiveStat(ItemEffectKind.BuffAttack, hero.Stats.Attack);
        Attack().Should().Be(expected);
        _ = hero.TickItemEffects().ToList();
        Attack().Should().Be(expected);
        _ = hero.TickItemEffects().ToList();
        Attack().Should().Be(20);
    }

    private CombatInstance Start(
        IReadOnlyList<Fighter> heroes,
        IReadOnlyList<Fighter> monsters,
        EncounterType encounter = EncounterType.Enemy,
        IDice? dice = null,
        int turnSeconds = TurnSeconds
    )
    {
        CombatInstance combat = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            encounter,
            heroes.Concat(monsters),
            Now,
            new CombatContext(Guid.NewGuid(), 1, 3)
        );
        combat.Start(dice ?? _dice, Now, turnSeconds);
        return combat;
    }

    private static FightAction Action(
        Fighter actor,
        FightActionType type,
        Guid? targetId = null,
        string? abilityCode = null
    ) => new(Guid.NewGuid(), actor.FighterId, type, targetId, abilityCode);

    private static Fighter Hero(
        int hp = 100,
        int mana = 50,
        int attack = 20,
        int defense = 10,
        int speed = 10,
        FighterItem[]? items = null
    ) =>
        Fighter.CreateHero(
            Guid.NewGuid(),
            "Hero",
            1,
            new FighterInitialState(
                hp,
                100,
                mana,
                50,
                new FighterStats(attack, defense, speed),
                [
                    new FighterAbility("fireball", "Fireball", 10, "SingleEnemy", 160),
                    new FighterAbility("heal", "Heal", 5, "SingleAlly", 35),
                ],
                items ?? []
            ),
            isFromMockedData: false,
            FighterVisual.Hero("warrior", 1, "bob1", 1)
        );

    private static Fighter HeroWithASwordAndAStrengthVial()
    {
        Guid heroId = Guid.NewGuid();
        return HeroFighterFactory.Create(
            new HeroCombatData
            {
                Hero = new HeroCombatSnapshot
                {
                    HeroId = heroId,
                    Name = "Aldric",
                    Level = 3,
                    CurrentHp = 120,
                    MaxHp = 120,
                    CurrentMana = 20,
                    MaxMana = 20,
                    Stats = new HeroCombatStats
                    {
                        Attack = 18,
                        Defense = 12,
                        Speed = 6,
                    },
                    Abilities = [],
                },
                Inventory = new CombatInventorySnapshot
                {
                    HeroId = heroId,
                    ActiveWeapon = new FighterWeapon(Guid.NewGuid(), null, "Training sword", 20),
                    StatModifiers =
                    [
                        new StatModifier(FighterStat.Attack, false, 3, StatModifierSource.Weapon),
                        new StatModifier(FighterStat.Attack, true, 10, StatModifierSource.Weapon),
                    ],
                    Items =
                    [
                        new CombatInventoryItem
                        {
                            ItemId = Guid.NewGuid(),
                            Name = "Strength vial",
                            Category = "VIAL",
                            Quantity = 1,
                            Effects = [new ItemEffect(ItemEffectKind.BuffAttack, true, 20, 3)],
                        },
                    ],
                },
            }
        );
    }

    private static Fighter Monster(
        int hp = 30,
        int attack = 10,
        int defense = 10,
        int speed = 5,
        int criticalChance = 10
    ) =>
        Fighter.CreateMonster(
            Guid.NewGuid(),
            "Goblin",
            1,
            new FighterInitialState(hp, hp, 0, 0, new FighterStats(attack, defense, speed), [], [])
            {
                CriticalChance = criticalChance,
            },
            FighterVisual.Monster("cave-goblin", isBoss: false)
        );

    /// <param name="percentRoll">What every percentage roll gives.</param>
    private sealed class MiddleDice(int percentRoll = 50) : IDice
    {
        public int Between(int minInclusive, int maxInclusive) =>
            maxInclusive - minInclusive == 99 ? percentRoll
            : minInclusive == 85 ? 100
            : minInclusive;
    }
}
