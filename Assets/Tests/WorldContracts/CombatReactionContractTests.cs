using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CombatReactionContractTests
    {
        // Fixture state is the only owner of these test actors. Every accepted output
        // mutates it and records the command; status events re-enter the real resolver.
        private sealed class World : ICombatReactionWorld, ICombatReactionDamageState
        {
            internal readonly HashSet<string> Actors = new(StringComparer.Ordinal) { "target", "source", "near-a", "near-b", "near-c" };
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
    }
}
