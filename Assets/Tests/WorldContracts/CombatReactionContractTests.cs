using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CombatReactionContractTests
    {
        // Fixture state is the only owner of these test actors. Every accepted output
        // mutates it and records the command; status events re-enter the real resolver.
        private sealed class World : ICombatReactionWorld, ICombatReactionDamageState, ICombatRadialDisplacementWorld, ICombatExtinguishWorld
        {
            internal readonly HashSet<string> Actors = new(StringComparer.Ordinal) { "target", "source", "near-a", "near-b", "near-c" };
            internal readonly Dictionary<string, (double x, double y)> Positions = new(StringComparer.Ordinal);
            internal readonly List<(string actor, double fraction)> Extinguished = new();
            internal readonly Dictionary<(string actor,string status),double> Statuses = new();
            internal readonly Dictionary<(string actor,string channel),double> Environment = new();
            internal readonly List<(string actor,string source,WeaponDamage damage)> Damage = new();
            internal readonly List<(string actor,string status,double amount,string source)> Added = new();
            internal readonly List<(string actor,string channel,double amount)> Emissions = new();
            internal readonly List<(string actor,string source,double x,double y,double impulse)> Motion = new();
            internal readonly List<(string actor,string source,CombatControl control,double seconds)> Controls = new();
            internal readonly List<(string actor,double dose)> Ignitions = new();
            internal readonly List<(string actor,double seconds)> ManaBlocks = new();
            internal readonly List<(string actor,double fraction)> Bleeding = new();
            internal readonly List<(string actor,double potency,double seconds)> Burning = new();
            internal readonly List<string> Order = new();
            internal readonly List<string> Nearby = new();
            internal CombatReactionResolver Resolver;
            internal ActorPopulation Bodies;
            internal bool RejectEmission, RejectIgnition, FailDamage;
            internal int ConsumedCommands, DamageCommands;
            internal double ConsumedAmount;
            internal double RequestedRadius;
            internal bool RequestedHostileOnly;
            public bool IsAvailable(string actor) => actor!=null && Actors.Contains(actor);
            public bool CanAddStatus(string actor,string status,double amount) => IsAvailable(actor) && !string.IsNullOrWhiteSpace(status) && double.IsFinite(amount) && amount>=0;
            public bool IsDamageExhausted(string actor) => Bodies?.Bodies.IsWeaponDamageExhausted(actor) == true;
            public bool CanDamage(string actor,WeaponDamage damage) => IsAvailable(actor) && (Bodies == null || Bodies.Bodies.CanReceiveWeaponDamage(actor));
            public bool CanDisplace(string actor) => IsAvailable(actor);
            public bool CanEmit(string actor,string channel,double amount) => IsAvailable(actor) && !RejectEmission;
            public bool CanControl(string actor,CombatControl control) => IsAvailable(actor);
            public bool CanBleed(string actor) => IsAvailable(actor);
            public bool CanIgnite(string actor,double dose) => IsAvailable(actor) && !RejectIgnition;
            public bool TryIgnite(string actor,double dose)
            {if(!CanIgnite(actor,dose))return false;Ignitions.Add((actor,dose));return true;}
            public bool CanBlockMana(string actor) => IsAvailable(actor);
            public bool TryBlockMana(string actor,double seconds)
            {if(!CanBlockMana(actor))return false;ManaBlocks.Add((actor,seconds));return true;}
            public bool TryReadEnvironment(string actor,string channel,out double value) => Environment.TryGetValue((actor,channel),out value);
            public double ReadStatus(string actor,string status) => Statuses.TryGetValue((actor,status),out double value)?value:0;
            public bool CanCorrodeArmor(string actor) => IsAvailable(actor);
            public bool TryCorrodeArmor(string actor,double fraction) => CanCorrodeArmor(actor) && fraction>=0 && fraction<=1;
            public bool TryConsumeInputs(string actor,IReadOnlyList<CombatStatusCost> costs,IReadOnlyList<CombatEnvironmentCost> environment)
            {
                if(!IsAvailable(actor))return false;
                foreach(var cost in costs)if(ReadStatus(actor,cost.Status)<cost.Amount)return false;
                foreach(var cost in environment)if(!Environment.TryGetValue((actor,cost.Channel),out double value)||value<cost.Amount)return false;
                foreach(var cost in costs){Statuses[(actor,cost.Status)]=ReadStatus(actor,cost.Status)-cost.Amount;ConsumedAmount+=cost.Amount;}
                foreach(var cost in environment)Environment[(actor,cost.Channel)]-=cost.Amount;
                ConsumedCommands++;Order.Add("consume:"+actor);return true;
            }
            public bool TryAddStatus(string actor,string status,double amount,string source)
            {
                if(!CanAddStatus(actor,status,amount))return false;
                Statuses[(actor,status)]=ReadStatus(actor,status)+amount;Added.Add((actor,status,amount,source));Order.Add("status:"+status);
                Resolver?.Publish(new CombatEvent(CombatEventKind.StatusApplied,status,source,actor,amount));return true;
            }
            public bool TryDamage(string actor,string source,WeaponDamage damage)
            {
                DamageCommands++;if(!CanDamage(actor,damage)||FailDamage)return false;
                if (Bodies != null && !Bodies.TryApplyWeaponDamage(actor, 1,
                    new BodyDamage(damage.Amount, damage.Penetration, (BodyDamageKind)damage.Kind, damage.Nonlethal, damage.ArmorWear), out _)) return false;
                Damage.Add((actor,source,damage));Order.Add("damage:"+actor);return true;
            }
            public bool TryDisplace(string actor,string source,double x,double y,double impulse)
            { if(!CanDisplace(actor))return false;Motion.Add((actor,source,x,y,impulse));Order.Add("move:"+actor);return true; }
            public bool TryEmit(string actor,string channel,double amount)
            { if(!CanEmit(actor,channel,amount))return false;Emissions.Add((actor,channel,amount));Order.Add("emit:"+channel);return true; }
            public bool TryControl(string actor,string source,CombatControl control,double seconds)
            { if(!CanControl(actor,control))return false;Controls.Add((actor,source,control,seconds));return true; }
            public bool TryBleed(string actor,double fraction)
            { if(!CanBleed(actor))return false;Bleeding.Add((actor,fraction));return true; }
            public bool TryBurn(string actor,double potency,double seconds)
            { if(!IsAvailable(actor))return false;Burning.Add((actor,potency,seconds));return true; }
            public bool TryReadRadialDirection(string originActor, string targetActor, out double x, out double y)
            {
                x = 0; y = 0;
                if (!Positions.TryGetValue(originActor, out var o) || !Positions.TryGetValue(targetActor, out var t)) return false;
                x = t.x - o.x; y = t.y - o.y;
                return x != 0 || y != 0;
            }
            public bool TryExtinguishBurn(string actor, double fraction)
            { if (!IsAvailable(actor)) return false; Extinguished.Add((actor, fraction)); return true; }
            public void CollectNearby(string origin,string source,double radius,bool hostileOnly,List<string> output)
            { RequestedRadius=radius;RequestedHostileOnly=hostileOnly;output.AddRange(Nearby); }
        }
        private static CombatEffectDefinition Hit(double amount) => CombatEffectDefinition.Damage(new(amount),.2,WeaponDamageKind.Blunt,false);
        [Test]
        public void FuelReactionConsumesActualInputBeforeDamage_AndUnrelatedGasDoesNotReact()
        {
            var world=new World();
            var reaction=new CombatReactionDefinition("fuel-fire",CombatEventKind.Impact,"fire",0,
                Array.Empty<CombatCondition>(),Array.Empty<CombatStatusCost>(),new[]{Hit(.1)},
                environmentCosts:new[]{new CombatEnvironmentCost("fuel",10)});
            var resolver=new CombatReactionResolver(world,new[]{reaction});
            world.Environment[("target","smoke")]=80;
            resolver.Publish(new CombatEvent(CombatEventKind.Impact,"fire","source","target"));
            Assert.That(world.Damage,Is.Empty);
            world.Environment[("target","fuel")]=15;
            resolver.Publish(new CombatEvent(CombatEventKind.Impact,"fire","source","target"));
            Assert.That(world.Damage.Count,Is.EqualTo(1));
            Assert.That(world.Environment[("target","fuel")],Is.EqualTo(5));
            resolver.Publish(new CombatEvent(CombatEventKind.Impact,"fire","source","target"));
            Assert.That(world.Damage.Count,Is.EqualTo(1));
            Assert.That(world.Environment[("target","smoke")],Is.EqualTo(80));
        }
        [Test]
        public void MissingFuelDoesNotSpendStatus_AndMissingStatusDoesNotSpendFuel()
        {
            var world=new World();
            var rule=new CombatReactionDefinition("mixed-cost",CombatEventKind.Impact,null,0,
                Array.Empty<CombatCondition>(),new[]{new CombatStatusCost("cold",2)},new[]{Hit(.1)},
                environmentCosts:new[]{new CombatEnvironmentCost("fuel",10)});
            var resolver=new CombatReactionResolver(world,new[]{rule});
            world.Statuses[("target","cold")]=2;
            resolver.Publish(new CombatEvent(CombatEventKind.Impact,null,null,"target"));
            Assert.That(world.ReadStatus("target","cold"),Is.EqualTo(2));
            world.Statuses[("target","cold")]=0;world.Environment[("target","fuel")]=10;
            resolver.Publish(new CombatEvent(CombatEventKind.Impact,null,null,"target"));
            Assert.That(world.Environment[("target","fuel")],Is.EqualTo(10));
            Assert.That(world.Damage,Is.Empty);
        }
        private static CombatReactionDefinition Rule(string id,CombatEffectDefinition[] effects,int priority=0,
            CombatCondition[] conditions=null,CombatStatusCost[] costs=null,CombatEventKind kind=CombatEventKind.Impact,
            string tag=null,double radius=0,int maximumTargets=1,bool hostileOnly=true) =>
            new(id,kind,tag,priority,conditions??Array.Empty<CombatCondition>(),costs??Array.Empty<CombatStatusCost>(),effects,radius,maximumTargets,hostileOnly);
        private static CombatReactionResolver Resolver(World world,params CombatReactionDefinition[] rules)
        { var resolver=new CombatReactionResolver(world,rules);world.Resolver=resolver;return resolver; }
        private static CombatEvent Impact(string tag=null,double value=0) => new(CombatEventKind.Impact,tag,"source","target",value,1,-.5);

        [TestCase(100, 1, true)]
        [TestCase(90, 2, false)]
        public void ExhaustedRealTissueOmitsFurtherDamageAndKeepsPhysicalOutputs(double firstDamage, int acceptedDamage, bool exhausted)
        {
            var plan = new BodyPlan("single", new[] { "core" }, new[] { "core" }, new[] { -1 }, new[] { 100d },
                new[] { "walk", "vital" }, new[] { 1d, 1d }, new[] { new[] { 1d, 1d } },
                physiology: new BodyPhysiologyRule(new[] { "vital" }, 0, 0, .1, .2, .3, .4, .1, .2));
            var people = new ActorPopulation(); people.ConfigureBodies(new[] { plan }, "single", "walk");
            Assert.That(people.TrySpawn("target", default, null, out _), Is.True);
            var world = new World { Bodies = people };
            var resolver = Resolver(world, Rule("successive-damage", new[] { Hit(firstDamage), Hit(5),
                CombatEffectDefinition.Displace(new CombatEffectAmount(240), 1, 0, false) }));
            resolver.Publish(Impact());
            Assert.That(people.Bodies.IsWeaponDamageExhausted("target"), Is.EqualTo(exhausted));
            Assert.That(people.TryReadParticipantHealth("target", out var health), Is.True);
            Assert.That(health.Down, Is.True);
            Assert.That(world.DamageCommands, Is.EqualTo(acceptedDamage));
            Assert.That(world.Motion.Count, Is.EqualTo(1));
            if (exhausted)
            {
                // The actual owner rejects another hit: the resolver explicitly omitted it.
                Assert.That(people.TryApplyWeaponDamage("target", 2, new BodyDamage(5, 0, BodyDamageKind.Blunt, false), out _), Is.False);
                int claims = world.ConsumedCommands;
                resolver.Publish(Impact());
                Assert.That(world.ConsumedCommands, Is.EqualTo(claims)); // fresh exhausted-target preflight rejects
            }
        }

        [TestCase("mana")]
        [TestCase("bleed")]
        [TestCase("burn")]
        public void OverflowingOutputMagnitudeDoesNotConsumeOrApplyEarlierOutput(string effect)
        {
            var world = new World(); world.Statuses[("target", "fuel")] = 2;
            var amount = new CombatEffectAmount(0, double.MaxValue);
            var output = effect == "mana" ? CombatEffectDefinition.BlockMana(amount) :
                effect == "bleed" ? CombatEffectDefinition.Bleed(amount) : CombatEffectDefinition.Burn(amount, 1);
            var resolver = Resolver(world, Rule("overflow", new[] { Hit(1), output },
                costs: new[] { new CombatStatusCost("fuel", 1) }));
            Assert.Throws<OverflowException>(() => resolver.Publish(Impact(value: 2)));
            Assert.That(world.ReadStatus("target", "fuel"), Is.EqualTo(2));
            Assert.That(world.ConsumedCommands, Is.Zero);
            Assert.That(world.DamageCommands, Is.Zero);
            Assert.That(world.ManaBlocks, Is.Empty);
            Assert.That(world.Bleeding, Is.Empty);
            Assert.That(world.Burning, Is.Empty);
            // A failed causal chain is cleared; a later finite event still runs normally.
            resolver.Publish(Impact(value: 0));
            Assert.That(world.ReadStatus("target", "fuel"), Is.EqualTo(1));
            Assert.That(world.DamageCommands, Is.EqualTo(1));
        }

        [Test]
        public void AuthoredConditionsCostsAndOrderedOutputsComposeUsingActualConsumedAmount()
        {
            var world=new World();world.Statuses[("target","stored-energy")]=4;world.Environment[("target","existing-light")]=.25;
            var damage=CombatEffectDefinition.Damage(new(1,2,4),.3,WeaponDamageKind.Pierce,true);
            var rule=Rule("arbitrary-composition",new[]{CombatEffectDefinition.AddStatus("result-state",new CombatEffectAmount(2)),damage,
                CombatEffectDefinition.Displace(new CombatEffectAmount(3),0,0,true),CombatEffectDefinition.Emit("owned-output",new CombatEffectAmount(5))},
                conditions:new[]{CombatCondition.Status("stored-energy",2),CombatCondition.Environment("existing-light",0,.5)},costs:new[]{new CombatStatusCost("stored-energy",2)},tag:"authored-impact");
            Resolver(world,rule).Publish(Impact("authored-impact",3));
            Assert.That(world.ReadStatus("target","stored-energy"),Is.EqualTo(2));
            Assert.That(world.Added.Single().amount,Is.EqualTo(2));Assert.That(world.Added.Single().source,Is.EqualTo("source"));
            Assert.That(world.Damage.Single().damage.Amount,Is.EqualTo(15));Assert.That(world.Damage.Single().damage.Penetration,Is.EqualTo(.3));
            Assert.That(world.Damage.Single().damage.Nonlethal,Is.True);Assert.That(world.Damage.Single().damage.Kind,Is.EqualTo(WeaponDamageKind.Pierce));
            Assert.That(world.Motion.Single().x,Is.EqualTo(1));Assert.That(world.Motion.Single().y,Is.EqualTo(-.5));Assert.That(world.Motion.Single().impulse,Is.EqualTo(3));
            Assert.That(world.Emissions.Single().amount,Is.EqualTo(5));
            Assert.That(world.Order,Is.EqualTo(new[]{"consume:target","status:result-state","damage:target","move:target","emit:owned-output"}));
        }
        [TestCase(10,0,"z-first","a-second")]
        [TestCase(0,0,"a-first","z-second")]
        public void PriorityThenStableIdDeterminesWhoCanConsumeCompetingStatus(int firstPriority,int secondPriority,string firstId,string secondId)
        {
            var world=new World();world.Statuses[("target","shared")]=2;
            var cost=new[]{new CombatStatusCost("shared",2)};
            var first=Rule(firstId,new[]{Hit(7)},firstPriority,costs:cost);
            var second=Rule(secondId,new[]{Hit(99)},secondPriority,costs:cost);
            Resolver(world,second,first).Publish(Impact());
            Assert.That(world.Damage.Single().damage.Amount,Is.EqualTo(7));Assert.That(world.ReadStatus("target","shared"),Is.Zero);
            Assert.That(world.ConsumedAmount,Is.EqualTo(2));
        }
        [Test]
        public void FailedStatusConditionEnvironmentConditionAndEventTagLeaveInputsUntouched()
        {
            var world=new World();world.Statuses[("target","input")]=3;
            var cost=new[]{new CombatStatusCost("input",1)};
            Resolver(world,
                Rule("status-denied",new[]{Hit(1)},conditions:new[]{CombatCondition.Status("missing",1)},costs:cost),
                Rule("environment-denied",new[]{Hit(1)},conditions:new[]{CombatCondition.Environment("absent",0,1)},costs:cost),
                Rule("tag-denied",new[]{Hit(1)},costs:cost,tag:"other-tag")).Publish(Impact("this-tag"));
            Assert.That(world.ReadStatus("target","input"),Is.EqualTo(3));Assert.That(world.ConsumedCommands,Is.Zero);Assert.That(world.Damage,Is.Empty);
        }
        [Test]
        public void ARejectedLaterOutputPreventsAllOutputsAndConsumption()
        {
            var world=new World{RejectEmission=true};world.Statuses[("target","input")]=2;
            Resolver(world,Rule("preflight",new[]{CombatEffectDefinition.AddStatus("would-have-applied",new CombatEffectAmount(1)),
                CombatEffectDefinition.Emit("unavailable-owner",new CombatEffectAmount(2))},costs:new[]{new CombatStatusCost("input",2)})).Publish(Impact());
            Assert.That(world.ReadStatus("target","input"),Is.EqualTo(2));Assert.That(world.ConsumedCommands,Is.Zero);
            Assert.That(world.Added,Is.Empty);Assert.That(world.Emissions,Is.Empty);
        }
        [Test]
        public void StatusCycleRunsEachRuleAndTargetOncePerCausalChainAndAllowsIndependentNextEvent()
        {
            var world=new World();var resolver=Resolver(world,
                Rule("a-to-b",new[]{CombatEffectDefinition.AddStatus("b",new CombatEffectAmount(1))},kind:CombatEventKind.StatusApplied,tag:"a"),
                Rule("b-to-a",new[]{CombatEffectDefinition.AddStatus("a",new CombatEffectAmount(1))},kind:CombatEventKind.StatusApplied,tag:"b"));
            var root=new CombatEvent(CombatEventKind.StatusApplied,"a","source","target",1);
            resolver.Publish(root);
            Assert.That(world.Added.Select(row=>row.status),Is.EqualTo(new[]{"b","a"}));Assert.That(world.ReadStatus("target","a"),Is.EqualTo(1));
            resolver.Publish(root);
            Assert.That(world.Added.Select(row=>row.status),Is.EqualTo(new[]{"b","a","b","a"}));
            Assert.That(world.ReadStatus("target","a"),Is.EqualTo(2));Assert.That(world.ReadStatus("target","b"),Is.EqualTo(2));
        }
        [Test]
        public void AreaOutputsDeduplicateIncludePrimaryAndRespectMaximumAvailableTargets()
        {
            var world=new World();world.Nearby.AddRange(new[]{"target","near-a","near-a","missing","near-b","near-c"});
            Resolver(world,Rule("area",new[]{Hit(4)},radius:6,maximumTargets:3,hostileOnly:false)).Publish(Impact());
            Assert.That(world.Damage.Select(row=>row.actor),Is.EqualTo(new[]{"target","near-a","near-b"}));
            Assert.That(world.RequestedRadius,Is.EqualTo(6));Assert.That(world.RequestedHostileOnly,Is.False);
        }
        [Test]
        public void AreaOutputPreflightChecksEverySelectedTargetBeforeSpendingPrimaryInput()
        {
            var world=new World();world.Statuses[("target","input")]=2;world.Nearby.Add("near-a");
            var effect=new RejectActorEffect("near-a");
            Resolver(world,Rule("area-preflight",new CombatEffectDefinition[]{effect},costs:new[]{new CombatStatusCost("input",2)},radius:2,maximumTargets:2)).Publish(Impact());
            Assert.That(world.ReadStatus("target","input"),Is.EqualTo(2));Assert.That(world.ConsumedCommands,Is.Zero);Assert.That(effect.Applied,Is.Empty);
        }
        private sealed class RejectActorEffect : CombatEffectDefinition
        {
            private readonly string rejected;internal readonly List<string> Applied=new();
            internal RejectActorEffect(string rejected)=>this.rejected=rejected;
            public override bool CanApply(ICombatReactionWorld world,CombatEvent fact,double consumed)=>fact.Target!=rejected;
            public override bool Apply(ICombatReactionWorld world,CombatEvent fact,double consumed){Applied.Add(fact.Target);return true;}
        }
        [Test]
        public void ANewDefinitionCompositionAddsANewReactionWithoutResolverOrWorldChanges()
        {
            var world=new World();world.Statuses[("target","new-input")]=3;
            var addedDefinition=Rule("new-content-name",new[]{CombatEffectDefinition.Control(CombatControl.Flee,new CombatEffectAmount(1,0,2)),
                CombatEffectDefinition.AddStatus("new-output",new CombatEffectAmount(0,0,3))},costs:new[]{new CombatStatusCost("new-input",2)},tag:"new-event-tag");
            Resolver(world,addedDefinition).Publish(Impact("new-event-tag"));
            Assert.That(world.Controls.Single().control,Is.EqualTo(CombatControl.Flee));Assert.That(world.Controls.Single().seconds,Is.EqualTo(5));
            Assert.That(world.ReadStatus("target","new-input"),Is.EqualTo(1));Assert.That(world.ReadStatus("target","new-output"),Is.EqualTo(6));
        }
        [Test]
        public void InsufficientOneOfSeveralInputsDoesNotPartiallyConsumeOrProduceEffects()
        {
            var world=new World();world.Statuses[("target","first-input")]=3;world.Statuses[("target","second-input")]=1;
            Resolver(world,Rule("atomic-inputs",new[]{Hit(5)},costs:new[]{new CombatStatusCost("first-input",2),new CombatStatusCost("second-input",2)})).Publish(Impact());
            Assert.That(world.ReadStatus("target","first-input"),Is.EqualTo(3));Assert.That(world.ReadStatus("target","second-input"),Is.EqualTo(1));
            Assert.That(world.ConsumedCommands,Is.Zero);Assert.That(world.Damage,Is.Empty);
        }
        [Test]
        public void BleedingAndBurningUseTheirOwnerCommandsInTheSameAuthoredOutputSequence()
        {
            var world=new World();
            Resolver(world,Rule("body-effects",new[]{CombatEffectDefinition.Bleed(new CombatEffectAmount(.15)),CombatEffectDefinition.Burn(new CombatEffectAmount(.4),8)})).Publish(Impact());
            Assert.That(world.Bleeding.Single().actor,Is.EqualTo("target"));Assert.That(world.Bleeding.Single().fraction,Is.EqualTo(.15));
            Assert.That(world.Burning.Single().actor,Is.EqualTo("target"));Assert.That(world.Burning.Single().potency,Is.EqualTo(.4));Assert.That(world.Burning.Single().seconds,Is.EqualTo(8));
        }
        [Test]
        public void ManaBlockAndIgnitionAreAuthoredOwnerCommandsAndMissingFlammablesDoNotConsumeInputs()
        {
            var world=new World();world.Statuses[("target","input")]=2;
            var resolver=Resolver(world,Rule("owner-effects",new[]{CombatEffectDefinition.Ignite(new CombatEffectAmount(2)),CombatEffectDefinition.BlockMana(new CombatEffectAmount(5))},costs:new[]{new CombatStatusCost("input",1)}));
            world.RejectIgnition=true;resolver.Publish(Impact());
            Assert.That(world.ReadStatus("target","input"),Is.EqualTo(2));Assert.That(world.ConsumedCommands,Is.Zero);Assert.That(world.ManaBlocks,Is.Empty);Assert.That(world.Ignitions,Is.Empty);
            world.RejectIgnition=false;resolver.Publish(Impact());
            Assert.That(world.ReadStatus("target","input"),Is.EqualTo(1));Assert.That(world.Ignitions.Single().dose,Is.EqualTo(2));Assert.That(world.ManaBlocks.Single().seconds,Is.EqualTo(5));
        }
        [Test]
        public void CommittedOutputFailureThrowsWithRuleAndTargetAndDoesNotRetryOrRefundSilently()
        {
            var world=new World{FailDamage=true};world.Statuses[("target","input")]=2;
            var resolver=Resolver(world,Rule("failing-rule",new[]{Hit(5)},costs:new[]{new CombatStatusCost("input",2)}));
            var error=Assert.Throws<InvalidOperationException>(()=>resolver.Publish(Impact()));
            Assert.That(error.Message,Does.Contain("failing-rule").And.Contain("target"));
            Assert.That(world.ReadStatus("target","input"),Is.Zero);Assert.That(world.ConsumedCommands,Is.EqualTo(1));
            Assert.That(world.DamageCommands,Is.EqualTo(1));Assert.That(world.Damage,Is.Empty);
            world.FailDamage=false;world.Statuses[("target","input")]=2;resolver.Publish(Impact());
            Assert.That(world.Damage.Single().damage.Amount,Is.EqualTo(5));Assert.That(world.DamageCommands,Is.EqualTo(2));
        }

        [Test]
        public void StopsEventCancelsLowerPriorityDefaultReactionsOnSameHit()
        {
            var world = new World();
            world.Statuses[("target", "#wet")] = 1;
            var quench = new CombatReactionDefinition("quench", CombatEventKind.Impact, "#combat-flame", 108,
                new[] { CombatCondition.Status("#wet", 1) },
                new[] { new CombatStatusCost("#wet", 1) },
                new[] { CombatEffectDefinition.Emit("gas.steam", new CombatEffectAmount(10)) },
                stopsEvent: true, visualCue: CombatReactionVisualCue.SteamQuench);
            var defaultFlame = new CombatReactionDefinition("default-flame", CombatEventKind.Impact, "#combat-flame", 0,
                Array.Empty<CombatCondition>(), Array.Empty<CombatStatusCost>(),
                new[] { CombatEffectDefinition.AddStatus("#combat-flame", new CombatEffectAmount(1)),
                    CombatEffectDefinition.Burn(new CombatEffectAmount(0.5), 4) });
            var notices = new List<(string id, CombatReactionVisualCue cue, double consumed, int targets)>();
            var resolver = Resolver(world, defaultFlame, quench);
            resolver.Committed += n => notices.Add((n.ReactionId, n.VisualCue, n.ConsumedAmount, n.AffectedTargets.Count));

            // First hit while wet: quenched, steam emitted, zero flame/burn!
            resolver.Publish(Impact("#combat-flame", 1));
            Assert.That(world.ReadStatus("target", "#wet"), Is.Zero);
            Assert.That(world.ReadStatus("target", "#combat-flame"), Is.Zero);
            Assert.That(world.Burning, Is.Empty);
            Assert.That(world.Emissions.Single().channel, Is.EqualTo("gas.steam"));
            Assert.That(notices.Single(), Is.EqualTo(("quench", CombatReactionVisualCue.SteamQuench, 1d, 1)));

            // Second hit after drying out: default flame/burn runs normally!
            resolver.Publish(Impact("#combat-flame", 1));
            Assert.That(world.ReadStatus("target", "#combat-flame"), Is.EqualTo(1));
            Assert.That(world.Burning.Count, Is.EqualTo(1));
        }

        [Test]
        public void ConsumeAllSpendsEntireStackAndScalesOutputsWithActualAmount()
        {
            var world = new World();
            var oilBlast = new CombatReactionDefinition("oil-blast", CombatEventKind.Impact, "#combat-flame", 105,
                new[] { CombatCondition.Status("#oil", 1) },
                new[] { new CombatStatusCost("#oil", 1, consumeAll: true) },
                new[] { CombatEffectDefinition.Damage(new CombatEffectAmount(1, 0, 2), 0.1, WeaponDamageKind.Blunt, false) },
                stopsEvent: true, visualCue: CombatReactionVisualCue.Explosion);
            var resolver = Resolver(world, oilBlast);

            // Below minimum threshold (0.5 < 1): rejected, stack untouched.
            world.Statuses[("target", "#oil")] = 0.5;
            resolver.Publish(Impact("#combat-flame", 1));
            Assert.That(world.ReadStatus("target", "#oil"), Is.EqualTo(0.5));
            Assert.That(world.Damage, Is.Empty);

            // Full 3 stacks: consumes all 3 and deals 1 + 2*3 = 7 damage!
            world.Statuses[("target", "#oil")] = 3;
            resolver.Publish(Impact("#combat-flame", 1));
            Assert.That(world.ReadStatus("target", "#oil"), Is.Zero);
            Assert.That(world.Damage.Single().damage.Amount, Is.EqualTo(7));
        }

        [Test]
        public void RadialDisplacementPushesNearbyOutwardAndFallsBackSafelyOnZeroDirectionPrimary()
        {
            var world = new World();
            world.Positions["target"] = (5, 2);
            world.Positions["near-a"] = (3, 2);
            world.Positions["near-b"] = (8, 4);
            world.Nearby.AddRange(new[] { "near-a", "near-b" });
            var blast = new CombatReactionDefinition("radial-blast", CombatEventKind.Impact, "#combat-flame", 100,
                Array.Empty<CombatCondition>(), Array.Empty<CombatStatusCost>(),
                new[] { CombatEffectDefinition.Displace(new CombatEffectAmount(100), 0, 1, CombatDisplacementMode.RadialFromOrigin) },
                radius: 4, maximumTargets: 4, hostileOnly: false);
            Resolver(world, blast).Publish(new CombatEvent(CombatEventKind.Impact, "#combat-flame", "source", "target", 1, 0, 0));

            Assert.That(world.Motion.Count, Is.EqualTo(3));
            // Primary target with (0,0) event direction falls back cleanly to (0, 1).
            Assert.That((world.Motion[0].actor, world.Motion[0].x, world.Motion[0].y), Is.EqualTo(("target", 0d, 1d)));
            // Nearby targets pushed radially outward from origin (5, 2).
            Assert.That((world.Motion[1].actor, world.Motion[1].x, world.Motion[1].y), Is.EqualTo(("near-a", -2d, 0d)));
            Assert.That((world.Motion[2].actor, world.Motion[2].x, world.Motion[2].y), Is.EqualTo(("near-b", 3d, 2d)));
        }

        [Test]
        public void SkipUnavailableAreaTargetsSkipsRejectedBystanderButStillRejectsPrimaryFailure()
        {
            var world = new World();
            world.Statuses[("target", "input")] = 2;
            world.Nearby.AddRange(new[] { "near-a", "near-b" });
            var rejectBystander = new RejectActorEffect("near-a");
            var rule = new CombatReactionDefinition("safe-area", CombatEventKind.Impact, null, 0,
                Array.Empty<CombatCondition>(), new[] { new CombatStatusCost("input", 2) },
                new CombatEffectDefinition[] { rejectBystander },
                radius: 3, maximumTargets: 3, hostileOnly: false, skipUnavailableAreaTargets: true);
            Resolver(world, rule).Publish(Impact());

            Assert.That(world.ReadStatus("target", "input"), Is.Zero);
            Assert.That(rejectBystander.Applied, Is.EqualTo(new[] { "target", "near-b" }));

            // If primary itself fails CanApply, input is NOT spent even with skipUnavailableAreaTargets=true.
            world.Statuses[("target", "input")] = 2;
            var rejectPrimary = new RejectActorEffect("target");
            var primaryFailRule = new CombatReactionDefinition("safe-area-primary-fail", CombatEventKind.Impact, null, 0,
                Array.Empty<CombatCondition>(), new[] { new CombatStatusCost("input", 2) },
                new CombatEffectDefinition[] { rejectPrimary },
                radius: 3, maximumTargets: 3, hostileOnly: false, skipUnavailableAreaTargets: true);
            Resolver(world, primaryFailRule).Publish(Impact());
            Assert.That(world.ReadStatus("target", "input"), Is.EqualTo(2));
            Assert.That(rejectPrimary.Applied, Is.Empty);
        }

        [Test]
        public void AuthoredDemoElementalSurfaceStatusAndReactionAssetsExecuteEndToEnd()
        {
            var demoCatalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var reactionCatalog = AssetDatabase.LoadAssetAtPath<CombatReactionCatalogSO>("Assets/Settings/World/Demo/CombatComposition/Combat reactions.asset");
            Assert.That(demoCatalog, Is.Not.Null);
            Assert.That(reactionCatalog, Is.Not.Null);

            // Compile the actual authored SO catalog via public API and verify status & reaction behavior.
            reactionCatalog.Compile(t => t.Key, c => c.Id, out var statuses, out var reactions);
            Assert.That(statuses.Select(s => s.Id), Does.Contain("#wet").And.Contain("#oil").And.Contain("#combat-protected"));
            Assert.That(reactions.Select(r => r.Id), Does.Contain("combat-reaction:oil-ignition")
                .And.Contain("combat-reaction:wet-steam-quench").And.Contain("combat-reaction:wet-conductor"));

            var world = new World();
            world.Positions["target"] = (5, 0);
            world.Positions["near-a"] = (7, 0);
            world.Nearby.Add("near-a");
            var notices = new List<(string id, CombatReactionVisualCue cue, double consumed, string[] targets)>();
            var resolver = new CombatReactionResolver(world, reactions);
            world.Resolver = resolver;
            resolver.Committed += n => notices.Add((n.ReactionId, n.VisualCue, n.ConsumedAmount, n.AffectedTargets.ToArray()));

            // 1. Oil 3 stacks + flame on stone floor (RejectIgnition=true) -> oil-ignition STILL detonates, consumes all 3 oil, amplifies flame/burn, radial knockback, Explosion cue!
            world.RejectIgnition = true;
            world.Statuses[("target", "#oil")] = 3;
            resolver.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-flame", "source", "target", 1, 0, 0));
            Assert.That(world.ReadStatus("target", "#oil"), Is.Zero);
            Assert.That(world.ReadStatus("target", "#combat-flame"), Is.EqualTo(3));
            Assert.That(world.Motion.Any(m => m.actor == "near-a" && m.x > 0), Is.True);
            Assert.That(notices.Any(n => n.id == "combat-reaction:oil-ignition" && n.cue == CombatReactionVisualCue.Explosion && n.consumed == 3), Is.True);

            // 2. Wet 2 stacks + flame -> wet-steam-quench consumes 1 wet, emits gas.steam, stops flame/burn, SteamQuench cue!
            world.Statuses[("target", "#combat-flame")] = 0;
            world.Statuses[("target", "#wet")] = 2;
            int burnsBefore = world.Burning.Count;
            resolver.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-flame", "source", "target", 1, 1, 0));
            Assert.That(world.ReadStatus("target", "#wet"), Is.EqualTo(1));
            Assert.That(world.ReadStatus("target", "#combat-flame"), Is.Zero);
            Assert.That(world.Burning.Count, Is.EqualTo(burnsBefore));
            Assert.That(world.Emissions.Any(e => e.channel == "gas.steam"), Is.True);
            Assert.That(notices.Any(n => n.id == "combat-reaction:wet-steam-quench" && n.cue == CombatReactionVisualCue.SteamQuench), Is.True);

            // 3. Wet 2 stacks + shock -> wet-conductor consumes all wet, chains stun & shock to near-a, ShockChain cue!
            world.Statuses[("target", "#wet")] = 2;
            resolver.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-shock", "source", "target", 1, 1, 0));
            Assert.That(world.ReadStatus("target", "#wet"), Is.Zero);
            Assert.That(world.ReadStatus("near-a", "#combat-shock"), Is.GreaterThanOrEqualTo(2));
            Assert.That(world.ReadStatus("near-a", "#combat-stun"), Is.GreaterThanOrEqualTo(1));
            Assert.That(notices.Any(n => n.id == "combat-reaction:wet-conductor" && n.cue == CombatReactionVisualCue.ShockChain && n.targets.Contains("near-a")), Is.True);

            // 4. Verify DemoCatalog itself instantiates cleanly into a live GridWorld with the new SOs!
            var clone = UnityEngine.Object.Instantiate(demoCatalog);
            try
            {
                using (var edit = new SerializedObject(clone))
                {
                    edit.FindProperty("campaignScenario").objectReferenceValue = null;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var live = clone.CreateNewGame(8, 4, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 411,
                    naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water"), Array.Empty<LiquidCellVolume>(), null, null));
                Assert.That(live, Is.Not.Null);
                Assert.That(live.Environment.Query.TryGetValue("gas.steam", new CellCoord(2, 0), out _), Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(clone); }
        }

        [Test]
        public void AuthoredSymmetricAndAsymmetricReactionsFollowPhysicalCausality()
        {
            var reactionCatalog = AssetDatabase.LoadAssetAtPath<CombatReactionCatalogSO>("Assets/Settings/World/Demo/CombatComposition/Combat reactions.asset");
            Assert.That(reactionCatalog, Is.Not.Null);
            reactionCatalog.Compile(t => t.Key, c => c.Id, out _, out var reactions);

            World Fresh(out CombatReactionResolver resolver, out List<(string id, CombatReactionVisualCue cue)> notices)
            {
                var w = new World();
                w.Positions["target"] = (5, 0);
                w.Positions["near-a"] = (7, 0);
                w.Nearby.Add("near-a");
                var list = new List<(string id, CombatReactionVisualCue cue)>();
                resolver = new CombatReactionResolver(w, reactions);
                w.Resolver = resolver;
                resolver.Committed += n => list.Add((n.ReactionId, n.VisualCue));
                notices = list;
                return w;
            }

            // 1. Symmetric Flame -> Oil: pouring oil onto an already-burning target detonates!
            {
                var w = Fresh(out var r, out var n);
                w.Statuses[("target", "#combat-flame")] = 2;
                w.TryAddStatus("target", "#oil", 2, "source");
                Assert.That(w.ReadStatus("target", "#oil"), Is.Zero);
                Assert.That(w.Damage.Any(d => d.actor == "near-a"), Is.True);
                Assert.That(n.Any(x => x.id == "combat-reaction:oil-splash-ignition" && x.cue == CombatReactionVisualCue.Explosion), Is.True);
            }

            // 2. Symmetric Flame -> Wet: pouring water onto a burning target extinguishes flame + burn and emits steam!
            {
                var w = Fresh(out var r, out var n);
                w.Statuses[("target", "#combat-flame")] = 2;
                w.TryAddStatus("target", "#wet", 2, "source");
                Assert.That(w.ReadStatus("target", "#combat-flame"), Is.Zero);
                Assert.That(w.ReadStatus("target", "#wet"), Is.EqualTo(1));
                Assert.That(w.Extinguished.Any(e => e.actor == "target" && e.fraction >= 1), Is.True);
                Assert.That(w.Emissions.Any(e => e.channel == "gas.steam"), Is.True);
                Assert.That(n.Any(x => x.id == "combat-reaction:water-extinguish-flame" && x.cue == CombatReactionVisualCue.SteamQuench), Is.True);
            }

            // 3. Symmetric Wet <-> Freeze: BOTH Wet->Freeze AND Freeze->Wet flash-freeze!
            {
                var w1 = Fresh(out var r1, out var n1);
                w1.Statuses[("target", "#wet")] = 2;
                r1.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-freeze", "source", "target", 1, 1, 0));
                Assert.That(w1.ReadStatus("target", "#wet"), Is.Zero);
                Assert.That(w1.ReadStatus("target", "#combat-freeze"), Is.GreaterThanOrEqualTo(3));
                Assert.That(n1.Any(x => x.id == "combat-reaction:wet-flash-freeze"), Is.True);

                var w2 = Fresh(out var r2, out var n2);
                w2.Statuses[("target", "#combat-freeze")] = 1;
                w2.TryAddStatus("target", "#wet", 1, "source");
                Assert.That(w2.ReadStatus("target", "#wet"), Is.Zero);
                Assert.That(w2.ReadStatus("target", "#combat-freeze"), Is.GreaterThanOrEqualTo(3));
                Assert.That(n2.Any(x => x.id == "combat-reaction:freeze-wet-flash-freeze"), Is.True);
            }

            // 4. Symmetric Darkness <-> Flame: flame dispels darkness, and burning target blocks incoming darkness!
            {
                var w1 = Fresh(out var r1, out _);
                w1.Statuses[("target", "#combat-darkness")] = 2;
                r1.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-flame", "source", "target", 1, 1, 0));
                Assert.That(w1.ReadStatus("target", "#combat-darkness"), Is.Zero);
                Assert.That(w1.ReadStatus("target", "#combat-flame"), Is.GreaterThanOrEqualTo(1));

                var w2 = Fresh(out var r2, out _);
                w2.Statuses[("target", "#combat-flame")] = 2;
                w2.Environment[("target", "light")] = 0; // dark cell
                r2.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-darkness", "source", "target", 1, 1, 0));
                Assert.That(w2.ReadStatus("target", "#combat-darkness"), Is.Zero, "Burning target must block darkness.");
                Assert.That(w2.ReadStatus("target", "#combat-flame"), Is.EqualTo(1.5).Within(1e-6));
            }

            // 5. Asymmetric Flame -> Freeze (quenches fire with steam, zero shatter damage) vs Freeze -> Flame (thermal shatter!)
            {
                var w = Fresh(out var r, out var n);
                w.Statuses[("target", "#combat-flame")] = 2;
                r.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-freeze", "source", "target", 1, 1, 0));
                Assert.That(w.ReadStatus("target", "#combat-flame"), Is.Zero);
                Assert.That(w.ReadStatus("target", "#combat-freeze"), Is.Zero);
                Assert.That(w.Damage, Is.Empty);
                Assert.That(w.Extinguished.Count, Is.EqualTo(1));
                Assert.That(w.Emissions.Any(e => e.channel == "gas.steam"), Is.True);
                Assert.That(n.Any(x => x.id == "combat-reaction:frost-quench-flame"), Is.True);
            }

            // 6. Asymmetric Bleeding -> Knockback (hemorrhage rupture: burst damage + blood loss + knockback)
            {
                var w = Fresh(out var r, out var n);
                w.Statuses[("target", "#combat-bleeding")] = 2;
                r.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-knockback", "source", "target", 1, 1, 0));
                Assert.That(w.ReadStatus("target", "#combat-bleeding"), Is.Zero);
                Assert.That(w.Damage.Single().damage.Amount, Is.GreaterThan(4));
                Assert.That(w.Bleeding.Single().fraction, Is.GreaterThan(0.15));
                Assert.That(w.Motion.Count, Is.EqualTo(1));
                Assert.That(n.Any(x => x.id == "combat-reaction:hemorrhage-rupture"), Is.True);
            }

            // 7. Asymmetric Darkness -> Fear (night terror amplifies fear straight past Flee threshold!)
            {
                var w = Fresh(out var r, out var n);
                w.Statuses[("target", "#combat-darkness")] = 1;
                r.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-fear", "source", "target", 1, 1, 0));
                Assert.That(w.ReadStatus("target", "#combat-darkness"), Is.Zero);
                Assert.That(w.Controls.Any(c => c.control == CombatControl.Flee), Is.True);
                Assert.That(n.Any(x => x.id == "combat-reaction:night-terror"), Is.True);
            }

            // 8. Asymmetric Freeze -> Knockback (shatter knockback deals heavy brittle damage + FrostShatter cue!)
            {
                var w = Fresh(out var r, out var n);
                w.Statuses[("target", "#combat-freeze")] = 2;
                r.Publish(new CombatEvent(CombatEventKind.Impact, "#combat-knockback", "source", "target", 1, 1, 0));
                Assert.That(w.ReadStatus("target", "#combat-freeze"), Is.Zero);
                Assert.That(w.Damage.Single().damage.Amount, Is.GreaterThan(5));
                Assert.That(n.Any(x => x.id == "combat-reaction:shatter-knockback" && x.cue == CombatReactionVisualCue.FrostShatter), Is.True);
            }
        }
    }
}
