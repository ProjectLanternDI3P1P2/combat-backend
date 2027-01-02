using Combat.Domain.Entities;
using Combat.Domain.Enums;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;
using Combat.Infrastructure.Persistence;
using Combat.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Combat.Test.Domain.Entities;

public sealed class EquipmentPowerTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static readonly IDice Normal = new FixedDice(50);

    private sealed class FixedDice(int roll) : IDice
    {
        public int Between(int low, int high) =>
            (low, high) switch
            {
                (1, 100) => roll,
                (85, 115) => 100,
                _ => low,
            };
    }

    private static PassivePower Power(
        PowerTrigger on,
        PowerOperation operation,
        int amount,
        int threshold = 1,
        int cooldown = 0
    ) =>
        new(
            operation.ToString(),
            operation.ToString(),
            "Test",
            on,
            operation,
            amount,
            threshold,
            cooldown
        );

    private static Fighter Hero(
        PassivePower[] powers,
        int hp = 100,
        int crit = 0,
        CombatTraits? traits = null,
        FighterItem[]? items = null
    ) =>
        Fighter.CreateHero(
            Guid.NewGuid(),
            "Aldric",
            9,
            new FighterInitialState(
                hp,
                100,
                30,
                30,
                new FighterStats(20, 0, 10),
                [
                    new FighterAbility("burst", "Burst", 6, "AllEnemies", 100),
                    new FighterAbility("heal", "Heal", 2, "SingleAlly", 10),
                ],
                items ?? []
            )
            {
                CriticalChance = crit,
                Traits = (traits ?? new CombatTraits { SpellCaster = true, MagicPower = 20 }) with
                {
                    Gear = new PowerState { Powers = powers, Endurance = 20 },
                },
            },
            false
        );

    private static Fighter Mob(int hp = 100, int hit = 1) =>
        Fighter.CreateMonster(
            Guid.NewGuid(),
            "Wisp",
            1,
            new FighterInitialState(hp, hp, 0, 0, new FighterStats(hit, 0, 1), [], [])
            {
                CriticalChance = 0,
            }
        );

    private static CombatInstance Start(params Fighter[] team)
    {
        var fight = CombatInstance.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            EncounterType.Boss,
            team,
            Now,
            new CombatContext(Guid.NewGuid(), 1, 1)
        );
        fight.Start(Normal, Now, 30);
        return fight;
    }

    private static FightAction Burst(Fighter hero) =>
        new(Guid.NewGuid(), hero.FighterId, FightActionType.Ability, AbilityCode: "burst");

    private static FightAction Attack(Fighter hero, Fighter other) =>
        new(Guid.NewGuid(), hero.FighterId, FightActionType.Attack, other.FighterId);

    [Fact]
    public void ThirdBlowConsumesReinforcedGuardOnce()
    {
        var h = Hero(
            [Power(PowerTrigger.Block, PowerOperation.NextGuard, 20, 2)],
            traits: new CombatTraits { BlockChance = 65, BlockPower = 50 }
        );
        var enemy = Mob(500, 20);
        var fight = Start(h, enemy);
        int Hit()
        {
            int before = h.CurrentHp;
            fight.Submit(Attack(h, enemy), Normal, Now);
            return before - h.CurrentHp;
        }
        int first = Hit();
        Assert.Equal(first, Hit());
        Assert.Equal(1, h.Traits.Gear!.Powers[0].Stacks);
        Assert.Equal(first * 80 / 100, Hit());
        Assert.Equal(0, h.Traits.Gear.Powers[0].Stacks);
        Assert.Equal(first, Hit());
    }

    [Fact]
    public void BloodboundHealsFromMissingHpOncePerMultiKill()
    {
        var h = Hero([Power(PowerTrigger.Kill, PowerOperation.MissingHealth, 6)], hp: 50);
        var fight = Start(h, Mob(5), Mob(5));
        fight.Submit(Burst(h), Normal, Now);
        Assert.Equal(53, h.CurrentHp);
    }

    [Fact]
    public void Hawkeye_CountsCriticalActionsAndBoostsJustOneTarget()
    {
        var h = Hero(
            [Power(PowerTrigger.CriticalStrike, PowerOperation.CriticalBoost, 25, 3)],
            crit: 65
        );
        var a = Mob(200);
        var b = Mob(200);
        var fight = Start(h, a, b);
        for (int i = 0; i < 3; i++)
            fight.Submit(Burst(h), Normal, Now);
        Assert.Equal([103, 110], new[] { a.CurrentHp, b.CurrentHp }.Order().ToArray());
        Assert.Equal(0, h.Traits.Gear!.Powers.Single().Charges);
    }

    [Fact]
    public void Windrunner_PreservesDodgeThroughACastAndConsumesItOnOneAttack()
    {
        var h = Hero([Power(PowerTrigger.Dodge, PowerOperation.NextAttack, 18)]);
        var m = Mob(200);
        var fight = Start(h, m);
        fight.Submit(Attack(h, m), new FixedDice(1), Now);
        fight.Submit(Burst(h), Normal, Now);
        Assert.Equal(180, m.CurrentHp);
        fight.Submit(Attack(h, m), Normal, Now);
        Assert.Equal(157, m.CurrentHp);
        fight.Submit(Attack(h, m), Normal, Now);
        Assert.Equal(137, m.CurrentHp);
    }

    [Fact]
    public void Astral_CarriesRemainderAcrossActionsAndReserveOnlyChargesDiscountedCostOnce()
    {
        var h = Hero([
            Power(PowerTrigger.ManaSpent, PowerOperation.ManaRefund, 3, 20),
            Power(PowerTrigger.Cast, PowerOperation.Reserve, 2),
        ]);
        var fight = Start(h, Mob(300));
        for (int i = 0; i < 4; i++)
            fight.Submit(Burst(h), Normal, Now);
        Assert.Equal(9, h.CurrentMana);
        Assert.Equal(4, h.Traits.Gear!.Powers[0].Charges);
        Assert.Equal(6, h.Abilities[0].ManaCost);
        h.SpendMana(5);
        Assert.Equal(4, h.Abilities[0].ManaCost);
        var action = Burst(h);
        fight.Submit(action, Normal, Now);
        fight.Submit(action, Normal, Now);
        Assert.Equal(0, h.CurrentMana);
        Assert.Equal(8, h.Traits.Gear.Powers[0].Charges);
        Assert.True(h.Traits.Gear.Powers[1].Spent);
        Assert.Equal(6, h.Abilities[0].ManaCost);
    }

    [Theory]
    [InlineData(6, 7)]
    [InlineData(28, 15)]
    public void Thornheart_OnlyBoostsGuardedHitsAndRespectsCap(int thorns, int reflected)
    {
        var h = Hero(
            [Power(PowerTrigger.Defend, PowerOperation.GuardThorns, 8)],
            traits: new CombatTraits { Thorns = thorns }
        );
        var m = Mob(200, 100);
        var fight = Start(h, m);
        fight.Submit(
            new FightAction(Guid.NewGuid(), h.FighterId, FightActionType.Defend),
            Normal,
            Now
        );
        Assert.Equal(200 - reflected, m.CurrentHp);
    }

    [Theory]
    [InlineData(39, 77)]
    [InlineData(40, 80)]
    public void Ravager_OnlyBoostsBasicAttacksStrictlyBelowFortyPercent(int hp, int remaining)
    {
        var h = Hero([Power(PowerTrigger.Attack, PowerOperation.DesperateAttack, 15)], hp);
        var m = Mob();
        var fight = Start(h, m);
        fight.Submit(Attack(h, m), Normal, Now);
        Assert.Equal(remaining, m.CurrentHp);
        fight.Submit(Burst(h), Normal, Now);
        Assert.Equal(remaining - 20, m.CurrentHp);
    }

    [Theory]
    [InlineData(60, 3)]
    [InlineData(100, 0)]
    public void Dawn_RequiresActualHealingAndProtectsTheRecipient(int hp, int barrier)
    {
        var h = Hero([Power(PowerTrigger.Heal, PowerOperation.AllyBarrier, 3, cooldown: 1)]);
        var ally = Hero([], hp);
        var fight = Start(h, ally, Mob());
        fight.Submit(
            new FightAction(
                Guid.NewGuid(),
                h.FighterId,
                FightActionType.Ability,
                ally.FighterId,
                "heal"
            ),
            Normal,
            Now
        );
        Assert.Equal(barrier, ally.Traits.Gear!.Barrier);
        Assert.Equal(0, h.Traits.Gear!.Barrier);
    }

    [Fact]
    public void DawnTriggersOnAHealingPotionButNotOnPassiveRegeneration()
    {
        var potion = new FighterItem(
            Guid.NewGuid(),
            "Potion",
            "POTION",
            1,
            [new ItemEffect(ItemEffectKind.RestoreHp, true, 25, 0)]
        );
        var h = Hero(
            [Power(PowerTrigger.Heal, PowerOperation.AllyBarrier, 3, cooldown: 1)],
            hp: 40,
            traits: new CombatTraits { HpRegen = 2 },
            items: [potion]
        );
        var m = Mob();
        var fight = Start(h, m);
        fight.Submit(Attack(h, m), Normal, Now);
        Assert.Equal(0, h.Traits.Gear!.Barrier);
        fight.Submit(
            new FightAction(
                Guid.NewGuid(),
                h.FighterId,
                FightActionType.Item,
                h.FighterId,
                ItemId: potion.ItemId
            ),
            Normal,
            Now,
            remainingQuantity: 0
        );
        Assert.Equal(2, h.Traits.Gear.Barrier);
    }

    [Fact]
    public void SpellAndManaCounters_CountActionsAndCarryExcessAcrossTargetsAndRetries()
    {
        var hero = Hero([
            Power(PowerTrigger.SpellCast, PowerOperation.SpellDamage, 35, 3),
            Power(PowerTrigger.ManaSpent, PowerOperation.Explosion, 30, 15),
        ]);
        var a = Mob();
        var b = Mob();
        var fight = Start(hero, a, b);
        fight.Submit(Burst(hero), Normal, Now);
        fight.Submit(Burst(hero), Normal, Now);
        var last = Burst(hero);
        var reply = fight.Submit(last, Normal, Now);
        Assert.Equal(reply, fight.Submit(last, Normal, Now));
        Assert.Equal(27, a.CurrentHp);
        Assert.Equal(27, b.CurrentHp);
        Assert.Equal(3, hero.Traits.Gear!.Powers[1].Charges);
        Assert.Equal(2, reply.Count(e => e.Type == FightEventType.PowerActivated));
        Assert.Equal(12, hero.CurrentMana);
    }

    [Fact]
    public void Ricochet_KillsSecondTargetWithoutRetriggeringOrStrikingDeadTargets()
    {
        var hero = Hero(
            [
                Power(PowerTrigger.Critical, PowerOperation.Ricochet, 30),
                Power(PowerTrigger.Kill, PowerOperation.Shockwave, 20),
            ],
            crit: 65
        );
        var a = Mob();
        var b = Mob(5);
        var c = Mob();
        var fight = Start(hero, a, b, c);
        var events = fight.Submit(Burst(hero), Normal, Now);
        Assert.Single(events, e => e.Type == FightEventType.PowerActivated);
        Assert.Equal(70, c.CurrentHp);
        Assert.True(b.IsKnockedOut);
        Assert.Single(events, e => e.Type == FightEventType.KnockedOut);
    }

    [Fact]
    public void DodgeRecovery_IsLimitedPerRoundAndAimIsConsumedEvenOnAMiss()
    {
        var hero = Hero(
            [
                Power(PowerTrigger.Dodge, PowerOperation.RecoverHealth, 4, cooldown: 1),
                Power(PowerTrigger.Dodge, PowerOperation.NextCritical, 20),
            ],
            hp: 50
        );
        var a = Mob();
        var fight = Start(hero, a, Mob());
        fight.Submit(Attack(hero, a), new FixedDice(1), Now);
        Assert.Equal(54, hero.CurrentHp);
        Assert.Equal(20, hero.CriticalChance);
        fight.Submit(Attack(hero, a), Normal, Now);
        Assert.Equal(0, hero.CriticalChance);
    }

    [Fact]
    public void BarrierAbsorbsBeforeLastStand_AndOnlyOneLethalBlowIsPrevented()
    {
        var hero = Hero(
            [
                Power(PowerTrigger.CombatStart, PowerOperation.Barrier, 12),
                Power(PowerTrigger.FatalDamage, PowerOperation.LastStand, 1),
            ],
            hp: 10
        );
        var mob = Mob(hit: 12);
        var fight = Start(hero, mob);
        fight.Submit(Attack(hero, mob), Normal, Now);
        Assert.Equal(10, hero.CurrentHp);
        Assert.Equal(0, hero.Traits.Gear!.Barrier);
        Assert.False(hero.Traits.Gear.Powers[1].Spent);
        fight.Submit(Attack(hero, mob), Normal, Now);
        Assert.Equal(1, hero.CurrentHp);
        Assert.True(hero.Traits.Gear.Powers[1].Spent);
        fight.Submit(Attack(hero, mob), Normal, Now);
        Assert.True(hero.IsKnockedOut);
    }

    [Fact]
    public async Task RehydrationKeepsSetCountersAndDoesNotApplyArcaneReserveTwice()
    {
        var token = TestContext.Current.CancellationToken;
        await using var db = new CombatDbContext(
            new DbContextOptionsBuilder<CombatDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options
        );
        var repo = new CombatInstanceRepository(db);
        var hero = Hero([
            Power(PowerTrigger.ManaSpent, PowerOperation.ManaRefund, 3, 20),
            Power(PowerTrigger.Cast, PowerOperation.Reserve, 2),
        ]);
        var fight = Start(hero, Mob(300));
        for (int i = 0; i < 5; i++)
            fight.Submit(Burst(hero), Normal, Now);
        Assert.Equal(4, hero.Abilities[0].ManaCost);
        await repo.AddAsync(fight, token);
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
        var loaded = (await repo.GetByIdAsync(fight.CombatId, token))!.Find(hero.FighterId)!;
        Assert.Equal(10, loaded.Traits.Gear!.Powers[0].Charges);
        Assert.Equal(6, loaded.InitialState.Abilities[0].ManaCost);
        Assert.Equal(4, loaded.Abilities[0].ManaCost);
    }

    [Fact]
    public async Task Rehydration_PreservesCommandsChargesAndRunScopedSurvival()
    {
        var token = TestContext.Current.CancellationToken;
        await using var db = new CombatDbContext(
            new DbContextOptionsBuilder<CombatDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options
        );
        var repo = new CombatInstanceRepository(db);
        var hero = Hero(
            [
                Power(PowerTrigger.FatalDamage, PowerOperation.LastStand, 1),
                Power(PowerTrigger.SpellCast, PowerOperation.SpellDamage, 35, 3),
            ],
            hp: 5
        );
        var fight = Start(hero, Mob(hit: 20));
        await repo.AddAsync(fight, token);
        await db.SaveChangesAsync(token);
        var command = Burst(hero);
        var events = fight.Submit(command, Normal, Now);
        await repo.UpdateAsync(fight, token);
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
        var loaded = (await repo.GetByIdAsync(fight.CombatId, token))!;
        Assert.Equal(events, loaded.Submit(command, Normal, Now));
        Assert.Equal(1, loaded.Find(hero.FighterId)!.Traits.Gear!.Powers[1].Charges);
        Assert.True(await repo.HasSpentLastStandAsync(fight.RunId, hero.ExternalId, token));
        Assert.False(await repo.HasSpentLastStandAsync(Guid.NewGuid(), hero.ExternalId, token));
        Assert.False(await repo.HasSpentLastStandAsync(fight.RunId, Guid.NewGuid(), token));
        loaded.Submit(Burst(hero), Normal, Now);
        Assert.Equal(CombatResult.Defeat, loaded.Result);
    }

    [Fact]
    public void BlocksAndThorns_CanCritAndGrantABarrierAfterThreeHits()
    {
        var hero = Hero(
            [
                Power(PowerTrigger.Thorns, PowerOperation.ThornCritical, 1),
                Power(PowerTrigger.Block, PowerOperation.Barrier, 12, 3),
            ],
            crit: 65,
            traits: new CombatTraits
            {
                BlockChance = 65,
                BlockPower = 50,
                Thorns = 20,
            }
        );
        var mob = Mob(hit: 20);
        var fight = Start(hero, mob);
        for (int i = 0; i < 3; i++)
            fight.Submit(Attack(hero, mob), Normal, Now);
        Assert.Equal(12, hero.Traits.Gear!.Barrier);
        Assert.Equal(
            3,
            fight.Events.Count(e => e.Label == "Thorns" && e.Amount == 3 && e.IsCritical)
        );
    }

    [Fact]
    public void HealingOnlyWardsAnInjuredRecipient_AndNeverRaisesTheDead()
    {
        var hero = Hero([Power(PowerTrigger.Heal, PowerOperation.AllyBarrier, 5)]);
        var ally = Hero([], hp: 60);
        var fight = Start(hero, ally, Mob());
        fight.Submit(
            new FightAction(
                Guid.NewGuid(),
                hero.FighterId,
                FightActionType.Ability,
                ally.FighterId,
                "heal"
            ),
            Normal,
            Now
        );
        Assert.Equal(70, ally.CurrentHp);
        Assert.Equal(5, ally.Traits.Gear!.Barrier);
        Assert.Equal(0, hero.Traits.Gear!.Barrier);
    }

    [Fact]
    public void StrengthBuff_LastsTwoOwnerTurnsAndNeverRaisesSpellDamage()
    {
        var hero = Hero([
            Power(PowerTrigger.Kill, PowerOperation.Strength, 5) with
            {
                Duration = 2,
            },
        ]);
        var weak = Mob(1);
        var other = Mob();
        var fight = Start(hero, weak, other);
        fight.Submit(Attack(hero, weak), Normal, Now);
        Assert.Equal(25, hero.AttackPower(false));
        Assert.Equal(20, hero.AttackPower(true));
        fight.Submit(Attack(hero, other), Normal, Now);
        fight.Submit(Attack(hero, other), Normal, Now);
        Assert.Equal(50, other.CurrentHp);
        Assert.Equal(20, hero.AttackPower(false));
        Assert.Equal(0, hero.Traits.Gear!.Powers[0].RemainingTurns);
    }

    [Fact]
    public void LowHealthBarrier_ProtectsOnEntryAndDoesNotRepeat()
    {
        var hero = Hero([Power(PowerTrigger.LowHp, PowerOperation.Barrier, 12)], hp: 20);
        var monster = Mob(hit: 8);
        var fight = Start(hero, monster);
        Assert.Equal(12, hero.Traits.Gear!.Barrier);
        fight.Submit(Attack(hero, monster), Normal, Now);
        fight.Submit(Attack(hero, monster), Normal, Now);
        Assert.Equal(16, hero.CurrentHp);
        Assert.True(hero.Traits.Gear.Powers[0].Spent);
    }

    [Fact]
    public void ExcessDrain_BecomesABoundedBarrierBeforeTheNextHit()
    {
        var hero = Hero(
            [Power(PowerTrigger.LifeSteal, PowerOperation.OverhealBarrier, 10)],
            traits: new CombatTraits { LifeSteal = 20 }
        );
        var mob = Mob(200);
        var fight = Start(hero, mob);
        for (int i = 0; i < 5; i++)
            fight.Submit(Attack(hero, mob), Normal, Now);
        Assert.Equal(9, hero.Traits.Gear!.Barrier);
        Assert.Equal(100, hero.CurrentHp);
    }

    [Fact]
    public void BloodPrice_CannotKillHolderAndDoesNotTriggerDefensivePowers()
    {
        var hero = Hero(
            [
                Power(PowerTrigger.Attack, PowerOperation.BloodPrice, 12),
                Power(PowerTrigger.DamageTaken, PowerOperation.Fortify, 5) with
                {
                    MaxStacks = 4,
                },
            ],
            hp: 33
        );
        var mob = Mob();
        var fight = Start(hero, mob);
        fight.Submit(Attack(hero, mob), Normal, Now);
        Assert.Equal(30, hero.CurrentHp);
        Assert.Equal(1, hero.Traits.Gear!.Powers[1].Stacks);
        fight.Submit(Attack(hero, mob), Normal, Now);
        Assert.Equal(29, hero.CurrentHp);
        Assert.Equal(58, mob.CurrentHp);
    }
}
