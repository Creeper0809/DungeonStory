using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Tactics;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class MultiWeaponContractTests
    {
        private static bool Individual(string item)=>item is "sword" or "rifle";
        private static int Mass(string item)=>item=="rifle"?3000:item=="sword"?1000:10;
        private static bool Shot(WeaponOutcome o)=>o.Kind is WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered or WeaponOutcomeKind.Misfire;
        private static T Json<T>(T value)=>JsonUtility.FromJson<T>(JsonUtility.ToJson(value));
        [Serializable] private sealed class SavedItems { public SavedItemInstance[] rows; }

        [Test]
        public void UnequippingTheActiveWeaponRoundTripsAnExplicitEmptySelection()
        {
            var fixture=new Fixture();
            Assert.That(fixture.Equipment.Commands.TryUnequip("a",fixture.Sword,out var reason),Is.True,reason);
            Assert.That(fixture.Equipment.Query.TryReadWeapon("a",out _),Is.False);
            fixture=fixture.Reload();
            Assert.That(fixture.Equipment.Query.TryReadWeapon("a",out _),Is.False,"An empty saved selection cannot silently equip a spare.");
            Assert.That(fixture.Owned,Is.EqualTo(2));
        }

        [Test]
        public void CarriedWeaponsUseTheExistingMassBudgetWithoutAFixedWeaponCount()
        {
            var small=new Fixture(capacity:5);
            Assert.That(small.Items.TryCreate("bag","sword",out _),Is.False,"The remaining 940g cannot fit another 1kg weapon.");
            Assert.That(small.Owned,Is.EqualTo(2));
            var large=new Fixture(capacity:10);
            Assert.That(large.Items.TryCreate("bag","sword",out _),Is.True);
            Assert.That(large.Owned,Is.EqualTo(3));
            Assert.That(large.Equipment.WeaponUse.TryReadEngagementWeapon("a",4,out var prepared),Is.True);
            Assert.That(prepared.Id,Is.EqualTo("rifle-spec"));
            Assert.That(large.Read().Instance,Is.EqualTo(large.Sword),"A planning query cannot change the equipped weapon.");
        }

        [Test]
        public void BagWeaponSwitchTakesItsAuthoredWearTime_AndCancellationReleasesOnlyTheCandidate()
        {
            var f=new Fixture();
            f.Tick(4);
            Assert.That(f.Equipment.Query.TryReadTask("a",out var task),Is.True);
            Assert.That(task.Kind,Is.EqualTo(EquipmentTaskKind.WeaponSwitch));
            Assert.That(f.Equipment.Work.TryReadTask("a",out _),Is.False,"Resident equip work must not advance the combat switch a second time.");
            Assert.That(f.Equipment.Work.AdvanceWear(task.Id,"a",100,out var completed,out _),Is.False);
            Assert.That(completed,Is.False);
            Assert.That(f.Equipment.Query.ReadLoadout("a").Single().Instance,Is.EqualTo(f.Sword));
            Assert.That(f.Items.TryRead(f.Rifle,out var candidate),Is.True);Assert.That(candidate.Reserved,Is.True);
            for(int i=0;i<9;i++)f.Tick(4);
            Assert.That(f.Read().Instance,Is.EqualTo(f.Sword));
            Assert.That(f.World.Outcomes.Any(Shot),Is.False);
            f.Equipment.WeaponUse.InterruptWeapon("a");
            Assert.That(f.Equipment.Query.TryReadTask("a",out _),Is.False);
            Assert.That(f.Items.TryRead(f.Rifle,out candidate),Is.True);Assert.That(candidate.Reserved,Is.False);
            Assert.That(f.Read().Instance,Is.EqualTo(f.Sword));
            Assert.That(f.Owned,Is.EqualTo(2));Assert.That(f.World.Bag.Count("ammo"),Is.EqualTo(6));
            Assert.That(f.Records.Count(s=>s.StartsWith("무기 교체")),Is.Zero);
        }

        [Test]
        public void MidSwitchJsonPreservesPhysicalWeapons_AndStowedMagazineAndPowerSurviveTheReturn()
        {
            var f=new Fixture();for(int i=0;i<5;i++)f.Tick(4);
            f=f.Reload();
            Assert.That(f.Read().Instance,Is.EqualTo(f.Sword));
            Until(f,()=>f.World.Outcomes.Any(o=>o.Instance==f.Rifle && Shot(o)),4);
            int shots=f.World.Outcomes.Count(o=>o.Instance==f.Rifle && Shot(o));
            var rifle=f.Equipment.Capture().weapons.Single(w=>w.instance==f.Rifle);
            Assert.That(rifle.loaded+shots,Is.EqualTo(6));
            double power=rifle.power;
            Assert.That(f.Records.Count(s=>s.StartsWith("무기 교체")),Is.EqualTo(1));
            f.Equipment.WeaponUse.InterruptWeapon("a");f.Equipment.AdvanceWeapons(2);
            Until(f,()=>f.Read().Instance==f.Sword,1);
            Assert.That(f.Equipment.Query.ReadLoadout("a").Select(w=>w.Instance),Is.EqualTo(new[]{f.Sword}));
            Assert.That(f.Equipment.Capture().weapons.Single(w=>w.instance==f.Rifle).loaded,Is.EqualTo(rifle.loaded));
            f=f.Reload();
            Assert.That(f.Equipment.Capture().weapons.Single(w=>w.instance==f.Rifle).power,Is.EqualTo(power));
            Assert.That(f.Equipment.Capture().returns,Is.Empty,"A combat spare stays in its personal bag.");
            f.Equipment.AdvanceWeapons(2);
            Until(f,()=>f.Read().Instance==f.Rifle,4);
            int later=f.World.Outcomes.Count(o=>o.Instance==f.Rifle && Shot(o));
            Assert.That(f.Equipment.Capture().weapons.Single(w=>w.instance==f.Rifle).loaded+shots+later+f.World.Bag.Count("ammo"),Is.EqualTo(6));
            Assert.That(f.Owned,Is.EqualTo(2));
        }

        [Test]
        public void AnAlreadyWornAlternativeKeepsItsOriginalClaimAcrossJsonAndCancellation()
        {
            var f=new Fixture(hands:2);
            Assert.That(f.Equipment.TryWearInitial("a",f.Rifle,out var reason),Is.True,reason);
            f.Equipment.AdvanceWeapons(2);
            f.Tick(1);Assert.That(f.Equipment.Capture().work.Single().selectionOnly,Is.True);
            f=f.Reload();
            Assert.That(f.Equipment.Query.ReadLoadout("a").Count,Is.EqualTo(2));
            f.Equipment.WeaponUse.InterruptWeapon("a");
            foreach(string id in new[]{f.Sword,f.Rifle}){Assert.That(f.Items.TryRead(id,out var item),Is.True);Assert.That(item.Reserved,Is.True);}
            f.Equipment.AdvanceWeapons(2);Until(f,()=>f.Read().Instance==f.Sword,1);
            Assert.That(f.Owned,Is.EqualTo(2));
            Assert.That(f.Equipment.Query.ReadLoadout("a").Count,Is.EqualTo(2));
        }

        [Test]
        public void OtherAmmoReservationsExcludeTheSpare_AndHandLossCancelsItsPhysicalClaim()
        {
            var f=new Fixture();
            Assert.That(f.World.Bag.TryReserve("other", "ammo",6,out var claim),Is.True);
            Assert.That(f.Equipment.WeaponUse.TryReadEngagementWeapon("a",4,out var selected),Is.True);
            Assert.That(selected.Id,Is.EqualTo("sword-spec"));
            f.Tick(4);Assert.That(f.Equipment.Query.TryReadTask("a",out _),Is.False);
            Assert.That(claim.Release(),Is.True);
            f.Tick(4);Assert.That(f.Equipment.Query.TryReadTask("a",out _),Is.True);
            f.Body.Functional=false;f.Tick(4);
            Assert.That(f.Equipment.Query.TryReadTask("a",out _),Is.False);
            Assert.That(f.Items.TryRead(f.Rifle,out var rifle),Is.True);Assert.That(rifle.Reserved,Is.False);
            Assert.That(f.World.Bag.Count("ammo"),Is.EqualTo(6));Assert.That(f.Owned,Is.EqualTo(2));
        }

        [Test]
        public void ADownedActorReleasesTheSwitchEvenWhenNoFurtherAttackIsRequested()
        {
            var f=new Fixture();f.Tick(4);f.World.Down=true;
            f.Equipment.AdvanceWeapons(.1);
            Assert.That(f.Equipment.Query.TryReadTask("a",out _),Is.False);
            Assert.That(f.Items.TryRead(f.Rifle,out var candidate),Is.True);Assert.That(candidate.Reserved,Is.False);
            Assert.That(f.Owned,Is.EqualTo(2));Assert.That(f.World.Bag.Count("ammo"),Is.EqualTo(6));
        }

        [Test]
        public void SwitchingCannotResetThePhysicalWeaponsAttackCooldown()
        {
            var f=new Fixture(wear:.1,hold:0);
            Until(f,()=>f.World.Outcomes.Any(o=>o.Instance==f.Rifle && Shot(o)),4);
            double before=f.Equipment.Capture().weapons.Single(w=>w.instance==f.Rifle).cooldown;
            f.Tick(1);Assert.That(f.Read().Instance,Is.EqualTo(f.Sword));
            f.Tick(4);Assert.That(f.Read().Instance,Is.EqualTo(f.Rifle));
            Assert.That(f.World.Outcomes.Count(o=>o.Instance==f.Rifle && Shot(o)),Is.EqualTo(1));
            Assert.That(f.Equipment.Capture().weapons.Single(w=>w.instance==f.Rifle).cooldown,Is.EqualTo(before-.2).Within(1e-8));
        }

        [Test]
        public void LosingSightDoesNotResetOrExtendTheRemainingWeaponCooldown()
        {
            var f=new Fixture(wear:.1,hold:0);
            Until(f,()=>f.World.Outcomes.Any(o=>o.Instance==f.Rifle && Shot(o)),4);
            double before=f.Equipment.Capture().weapons.Single(w=>w.instance==f.Rifle).cooldown;
            f.Tick(4,sight:false);f.Tick(4);
            Assert.That(f.World.Outcomes.Count(o=>o.Instance==f.Rifle && Shot(o)),Is.EqualTo(1));
            Assert.That(f.Equipment.Capture().weapons.Single(w=>w.instance==f.Rifle).cooldown,Is.EqualTo(before-.2).Within(1e-8));
        }

        [Test]
        public void MinimumHoldAndRelativeAdvantagePreventDistanceBoundaryOscillation()
        {
            var f=new Fixture(wear:.1,hold:1.5,rifleContact:.9);
            Until(f,()=>f.Read().Instance==f.Rifle,4);
            for(int i=0;i<50;i++)
            {
                f.Equipment.AdvanceWeapons(.1);
                Assert.That(f.Equipment.WeaponUse.TryReadEngagementWeapon("a",i%2==0?1:2,out var selected),Is.True);
                Assert.That(selected.Id,Is.EqualTo("rifle-spec"));
            }
            Assert.That(f.Equipment.Query.TryReadTask("a",out _),Is.False);
            Assert.That(f.Records.Count(s=>s.StartsWith("무기 교체")),Is.EqualTo(1));
        }

        [Test]
        public void InvalidSelectedWeaponOrSwitchPayloadRejectsWithoutChangingTheOriginal()
        {
            var f=new Fixture();f.Tick(4);
            var saved=Json(f.Equipment.Capture());saved.weaponSelections.Single().instance=f.Rifle;
            Assert.Throws<ArgumentException>(()=>f.Reload(saved));
            Assert.That(f.Read().Instance,Is.EqualTo(f.Sword));Assert.That(f.Owned,Is.EqualTo(2));
            saved=Json(f.Equipment.Capture());saved.work.Single().selectionOnly=true;
            Assert.Throws<ArgumentException>(()=>f.Reload(saved));
            Assert.That(f.Items.TryRead(f.Rifle,out var rifle),Is.True);Assert.That(rifle.Reserved,Is.True);
        }

        private static void Until(Fixture f,Func<bool> condition,int distance)
        {for(int i=0;i<150 && !condition();i++)f.Tick(distance);Assert.That(condition(),Is.True);}

        private sealed class Hands : IBodyAttachments
        {
            internal bool Functional=true;internal readonly int Count;
            internal Hands(int count)=>Count=count;
            public long AttachmentRevision(string actor)=>Functional?1:2;
            public string ReadBodyPlan(string actor)=>"body";
            public bool HasAttachment(string actor,string slot,string kind)=>kind=="hand" && (slot=="hand0" || Count==2 && slot=="hand1");
            public bool CanUseAttachment(string actor,string slot,double minimum)=>Functional && HasAttachment(actor,slot,"hand");
            public void CollectCompatibleAttachments(string actor,string kind,double minimum,List<BodyAttachmentPoint> output)
            {output.Clear();if(Functional && kind=="hand")for(int i=0;i<Count;i++)output.Add(new BodyAttachmentPoint("hand"+i,1));}
        }
        private sealed class World : IWeaponWorld
        {
            private sealed class Claim : IWeaponAmmoClaim
            {
                private readonly StockReservation reservation;
                public string Item { get; }
                public int Units { get; }
                public Claim(string item, int units, StockReservation reservation) { Item = item; Units = units; this.reservation = reservation; }
                public bool Consume() => reservation.Consume();
                public bool Release() => reservation.Release();
            }
            public EquipmentRuntime Equipment;
            public readonly StockInventory Bag;
            public World(int capacity) => Bag=new StockInventory(capacity,massGrams:Mass,requiresIdentity:Individual);
            public readonly List<WeaponOutcome> Outcomes = new();
            public readonly List<(string Target, WeaponGasExposure Airborne)> Statuses = new();
            public readonly List<double> Suppressions = new();
            public bool DefenderConstruct;
            public bool Down;
            public double Mana = 100, Injury;
            public bool TryReadCombatant(string actor, out CombatantStats value) { value = new CombatantStats(actor=="a" && Down, construct: actor == "b" && DefenderConstruct); return actor == "a" || actor == "b"; }
            public bool TrySpendMana(string actor, double amount) { if (amount > Mana) return false; Mana -= amount; return true; }
            public bool TryApplyWeaponDamage(string target, uint seed, WeaponDamage harm) { Injury += harm.Amount; return true; }
            public void ApplyWeaponStatus(WeaponEngagement engagement, AmmunitionEffects effects, double potency, double duration, double suppression, WeaponGasExposure airborne)
            { Statuses.Add((engagement.Defender, airborne)); Suppressions.Add(suppression); }
            public bool TryReserveAmmunition(string actor, string owner, string item, int maximum, out IWeaponAmmoClaim claim)
            {
                claim = null; int units = Math.Min(maximum, Bag.Available(item));
                if (units == 0 || !Bag.TryReserve(owner, item, units, out var reservation)) return false;
                claim = new Claim(item, units, reservation); return true;
            }
            public bool TryResumeAmmunition(string actor, string owner, string item, int units, out IWeaponAmmoClaim claim)
            {
                if (!TryReserveAmmunition(actor, owner, item, units, out claim)) return false;
                if (claim.Units == units) return true; Assert.That(claim.Release(), Is.True); claim = null; return false;
            }
            public bool TryReturnAmmunition(string actor, string item, int units) => Bag.TryAdd(item, units);
            public bool TryDropWeapon(string actor, string instance, string site, int x, int y) => Equipment.TryDropWeapon(actor, instance, site, x, y);
            public void PullTarget(string target, WeaponEngagement context) { }
            public void PublishWeaponOutcome(WeaponOutcome outcome) => Outcomes.Add(outcome);
        }
        private sealed class Fixture
        {
            internal readonly World World;
            internal readonly Hands Body;
            internal readonly ItemInstances Items=new(Individual);
            internal readonly EquipmentRuntime Equipment;
            internal readonly List<string> Records=new();
            internal string Sword,Rifle;
            private readonly int capacity;
            private readonly double wear,hold,contact;
            internal Fixture(int capacity=10,int hands=1,double wear=1.2,double hold=1.5,double rifleContact=.04,bool restore=false)
            {
                this.capacity=capacity;this.wear=wear;this.hold=hold;contact=rifleContact;
                World=new World(capacity);Body=new Hands(hands);Items.RegisterContainer("bag",World.Bag);
                Equipment=new EquipmentRuntime(Items,Body,_=>"bag",()=>true,(_,text)=>Records.Add(text));
                var material=new WeaponMaterialSpec("steel",1,1,1,1,1);
                var handling=new WeaponHandlingSettings(hold,.25);
                var sword=new WeaponSpec("sword-spec",new[]{new WeaponVerb(WeaponAttackKind.Melee,WeaponDamageKind.Slash,10,1,1,0)},
                    new[]{new WeaponRangeProfile(WeaponRangeBand.Contact,1,1)},1,Array.Empty<AmmunitionSpec>(),0,0,WeaponModes.Aimed,false,0,0,0,100,material,handling:handling);
                var rifle=new WeaponSpec("rifle-spec",new[]{new WeaponVerb(WeaponAttackKind.Projectile,WeaponDamageKind.Pierce,10,1,3,0,20)},
                    new[]{new WeaponRangeProfile(WeaponRangeBand.Contact,rifleContact,1),new WeaponRangeProfile(WeaponRangeBand.Near,1,1)},5,
                    new[]{new AmmunitionSpec("ammo",AmmunitionEffects.None)},6,.5,WeaponModes.Aimed,false,0,0,0,100,material,
                    traits:WeaponTraits.Powered,traitTuning:new WeaponTraitTuning(powerCost:7),handling:handling);
                EquipmentDefinition Definition(string id,WeaponSpec spec,double time)=>new(id+"-equipment",id,id,new EquipmentLayer("weapon",0),
                    new[]{new EquipmentMountRequirement("hand")},Array.Empty<string>(),new[]{EquipmentFeatures.CombatWeapon(spec)},time,occupiesMounts:true);
                Equipment.Configure(new[]{Definition("sword",sword,wear==.1?.1:.6),Definition("rifle",rifle,wear)});
                World.Equipment=Equipment;Equipment.BindWeapons(World);
                if(restore)return;
                Assert.That(Items.TryCreate("bag","sword",out Sword),Is.True);
                Assert.That(Items.TryCreate("bag","rifle",out Rifle),Is.True);
                Assert.That(World.Bag.TryAdd("ammo",6),Is.True);
                Assert.That(Equipment.TryWearInitial("a",Sword,out var reason),Is.True,reason);
                Equipment.AdvanceWeapons(2);
            }
            internal int Owned {get{var list=new List<ItemInstanceView>();Items.Collect("bag",list);return list.Count;}}
            internal WeaponUseView Read(){Assert.That(Equipment.Query.TryReadWeapon("a",out var value),Is.True);return value;}
            internal void Tick(int distance,bool sight=true)
            {
                Equipment.AdvanceWeapons(.1);
                EngagementExecutor.Advance(Equipment.WeaponUse,new WeaponEngagement("a","b","home",0,0,distance,0,sight),.1);
            }
            internal Fixture Reload(EquipmentCheckpoint data=null)
            {
                var next=new Fixture(capacity,Body.Count,wear,hold,contact,restore:true){Sword=Sword,Rifle=Rifle};
                if(World.Bag.Count("ammo")>0)Assert.That(next.World.Bag.TryAdd("ammo",World.Bag.Count("ammo")),Is.True);
                next.Items.Restore(Json(new SavedItems { rows=Items.Capture() }).rows);
                next.Equipment.Restore(data??Json(Equipment.Capture()));
                next.Body.Functional=Body.Functional;
                return next;
            }
        }
    }
}
