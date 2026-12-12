using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using NUnit.Framework;
namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ProjectileShieldContractTests
    {
        private sealed class Hands : IBodyAttachments
        {
            internal bool Functional=true;
            public long AttachmentRevision(string actor)=>Functional?1:2;
            public string ReadBodyPlan(string actor)=>"hands";
            public bool HasAttachment(string actor,string slot,string kind)=>kind=="hand"&&(slot=="left"||slot=="right");
            public bool CanUseAttachment(string actor,string slot,double minimumFunction)=>Functional&&(slot=="left"||slot=="right");
            public void CollectCompatibleAttachments(string actor,string kind,double minimumFunction,List<BodyAttachmentPoint> output)
            {output.Clear();if(kind=="hand"&&Functional){output.Add(new("left",1));output.Add(new("right",1));}}
        }
        private sealed class Fixture
        {
            internal readonly ItemInstances Items=new(item=>item!="ammo");
            internal readonly StockInventory Target=new(100,requiresIdentity:item=>item!="ammo"),Source=new(100,requiresIdentity:item=>item!="ammo");
            internal readonly Hands Body=new();internal readonly EquipmentRuntime Gear;internal readonly string Shield;
            internal Fixture(double wear=0,double impact=10000,WeaponSpec gun=null)
            {
                Items.RegisterContainer("target",Target);Items.RegisterContainer("source",Source);
                Gear=new EquipmentRuntime(Items,Body,actor=>actor,()=>true,null);
                var shield=new EquipmentDefinition("shield-definition","shield-item","shield",new EquipmentLayer("held",0,2),new[]{new EquipmentMountRequirement("hand")},Array.Empty<string>(),new[]{EquipmentFeatures.Shield(new ProjectileShieldDefinition(90,0,8,impact,wear))},occupiesMounts:true);
                var definitions=new List<EquipmentDefinition>{shield};if(gun!=null)definitions.Add(new("gun-definition","gun-item","gun",new EquipmentLayer("held",0,2),new[]{new EquipmentMountRequirement("hand")},Array.Empty<string>(),new[]{EquipmentFeatures.CombatWeapon(gun)}));
                Gear.Configure(definitions.ToArray());Assert.That(Items.TryCreate("target","shield-item",out var id),Is.True);Shield=id;
                Assert.That(Gear.TryWearInitial("target",id,out var reason),Is.True,reason);
                if(gun!=null){Assert.That(Items.TryCreate("source","gun-item",out var weapon),Is.True);Assert.That(Gear.TryWearInitial("source",weapon,out reason),Is.True,reason);Assert.That(Source.TryAdd("ammo",80),Is.True);}
            }
            internal WeaponEngagement Shot(int x=0,int y=0)=>new("source","target","local",x,y,3,0,true);
        }
        [Test]
        public void FacingArcRangeActualMountFunctionAndConditionDetermineCoverage()
        {
            var f=new Fixture(wear:.01,impact:100);var damage=new WeaponDamage(10,0,WeaponDamageKind.Pierce,false);
            Assert.That(f.Gear.TryBlockProjectile(f.Shot(),damage),Is.False,"No guard direction is invented for a stationary actor.");
            f.Gear.FaceGuard("target",-1,0);
            Assert.That(f.Gear.TryBlockProjectile(f.Shot(),damage),Is.True);
            Assert.That(f.Items.TryRead(f.Shield,out var physical),Is.True);Assert.That(physical.Condition,Is.EqualTo(.9).Within(1e-9));
            Assert.That(f.Gear.TryBlockProjectile(f.Shot(6),damage),Is.False,"An attack from behind bypasses the frontal shield.");
            Assert.That(f.Gear.TryBlockProjectile(f.Shot(0,6),damage),Is.False,"An attack outside the authored arc bypasses it.");
            Assert.That(f.Gear.TryBlockProjectile(f.Shot(-10),damage),Is.False,"The authored distance envelope is respected.");
            f.Body.Functional=false;Assert.That(f.Gear.TryBlockProjectile(f.Shot(),damage),Is.False);
            f.Body.Functional=true;Assert.That(f.Items.TryWear(f.Shield,1),Is.True);Assert.That(f.Gear.TryBlockProjectile(f.Shot(),damage),Is.False);
        }
        [Test]
        public void GuardFacingPersistsWithTheSameEquippedPhysicalShield()
        {
            var f=new Fixture();f.Gear.FaceGuard("target",-3,0);var saved=f.Gear.Capture();
            var loaded=new EquipmentRuntime(f.Items,f.Body,actor=>actor,()=>true,null);loaded.Configure(f.Gear.Query.Definitions.ToArray());loaded.Restore(saved);
            Assert.That(loaded.TryBlockProjectile(f.Shot(),new WeaponDamage(3,0,WeaponDamageKind.Pierce,false)),Is.True);
            Assert.That(loaded.Query.ReadLoadout("target").Single().Instance,Is.EqualTo(f.Shield));
            saved.guardFacing[0].x=2;
            var invalid=new EquipmentRuntime(f.Items,f.Body,actor=>actor,()=>true,null);invalid.Configure(f.Gear.Query.Definitions.ToArray());
            Assert.Throws<ArgumentException>(()=>invalid.Restore(saved));
        }
        [Test]
        public void CorrosionWearsActualProtectionAndAnUnarmoredActorIsAValidNoOp()
        {
            var f=new Fixture();Assert.That(f.Gear.TryCorrodeArmor("unarmored",.2),Is.True);Assert.That(f.Gear.TryCorrodeArmor("target",.2),Is.True);
            Assert.That(f.Items.TryRead(f.Shield,out var item),Is.True);Assert.That(item.Condition,Is.EqualTo(.8).Within(1e-9));
            f.Gear.FaceGuard("target",-1,0);Assert.That(f.Gear.TryBlockProjectile(f.Shot(),new WeaponDamage(9000,0,WeaponDamageKind.Pierce,false)),Is.False,"Corroded shield has less actual stopping capacity.");
            Assert.That(f.Gear.TryCorrodeArmor("target",double.NaN),Is.False);
        }
        private sealed class World : IWeaponWorld,IWeaponProjectileDefense
        {
            private readonly Fixture f;internal readonly List<WeaponOutcome> Outcomes=new();internal int DamageCalls;internal double ManaSpent,TargetDamage,TargetSuppression;
            internal World(Fixture f)=>this.f=f;
            public bool TryReadCombatant(string actor,out CombatantStats value){bool target=actor=="target";value=new(target&&TargetDamage>=1000,health:target?Math.Max(0,1-TargetDamage/1000):1,suppression:target?TargetSuppression:0,shooting:100,dexterity:20);return actor=="source"||target;}
            public bool TrySpendMana(string actor,double amount){if(ManaSpent+amount>1000)return false;ManaSpent+=amount;return true;}
            public bool TryApplyWeaponDamage(string target,uint seed,WeaponDamage damage){if(target!="target")return false;DamageCalls++;TargetDamage+=damage.Amount;return true;}
            public void ApplyWeaponStatus(WeaponEngagement engagement,AmmunitionEffects effects,double potency,double duration,double suppression,WeaponGasExposure airborne)
            {if(effects!=AmmunitionEffects.None||airborne.Amount!=0)throw new InvalidOperationException("No ammunition status or gas is authored in this fixture.");TargetSuppression+=suppression;}
            private sealed class Claim : IWeaponAmmoClaim
            {private readonly StockReservation held;public string Item{get;}public int Units{get;}internal Claim(StockReservation held,string item,int units){this.held=held;Item=item;Units=units;}public bool Consume()=>held.Consume();public bool Release()=>held.Release();}
            public bool TryReserveAmmunition(string actor,string owner,string item,int maximum,out IWeaponAmmoClaim claim)
            {claim=null;if(!f.Items.TryReserveContents(actor,owner,item,maximum,out var held,out int units))return false;claim=new Claim(held,item,units);return true;}
            public bool TryResumeAmmunition(string actor,string owner,string item,int units,out IWeaponAmmoClaim claim)=>TryReserveAmmunition(actor,owner,item,units,out claim);
            public bool TryReturnAmmunition(string actor,string item,int units)=>f.Items.TryReturnContents(actor,item,units);
            public bool TryDropWeapon(string actor,string instance,string site,int x,int y)=>throw new InvalidOperationException("This fixture uses projectile weapons, not throws.");
            public void PullTarget(string target,WeaponEngagement context)=>throw new InvalidOperationException("No pulling trait is authored in this fixture.");
            public void PublishWeaponOutcome(WeaponOutcome outcome)=>Outcomes.Add(outcome);
            public void Face(string actor,double x,double y)=>f.Gear.FaceGuard(actor,x,y);
            public bool TryBlockProjectile(WeaponEngagement engagement,WeaponDamage damage)=>f.Gear.TryBlockProjectile(engagement,damage);
        }
        private static WeaponSpec Gun(bool physical,double mana)=>new("arbitrary-gun",new[]{new WeaponVerb(WeaponAttackKind.Projectile,WeaponDamageKind.Pierce,1,0,.1,1,10,physical)},new[]{new WeaponRangeProfile(WeaponRangeBand.Near,1,1)},8,new[]{new AmmunitionSpec("ammo",AmmunitionEffects.None)},10,.01,WeaponModes.Aimed,false,0,0,mana,100,new WeaponMaterialSpec("material",1,1,1,1,1));
        [TestCase(true,2)]
        [TestCase(false,0)]
        public void SharedWeaponExecutionBlocksOnlyPhysicalProjectilesIndependentlyOfManaCost(bool physical,double mana)
        {
            var f=new Fixture(gun:Gun(physical,mana));var world=new World(f);f.Gear.BindWeapons(world);f.Gear.FaceGuard("target",-1,0);
            for(int i=0;i<64;i++){f.Gear.AdvanceWeapons(.1);f.Gear.WeaponUse.AdvanceWeapon(f.Shot(),.1);}
            Assert.That(world.Outcomes.Any(value=>value.Kind==WeaponOutcomeKind.Blocked),Is.EqualTo(physical));
            if(physical)Assert.That(world.DamageCalls,Is.Zero);else Assert.That(world.DamageCalls,Is.GreaterThan(0));
            Assert.That(f.Items.AvailableContents("source","ammo"),Is.LessThan(80),"A blocked shot still uses its real ammunition.");
            if(mana>0)Assert.That(world.ManaSpent,Is.GreaterThan(0));
        }
        [Test]
        public void ZeroDamageDeliveryWeaponKeepsZeroFractionAndItsAuthoredCadence()
        {
            var spec=new WeaponSpec("delivery",new[]{new WeaponVerb(WeaponAttackKind.Melee,WeaponDamageKind.Blunt,0,0,.7,1)},new[]{new WeaponRangeProfile(WeaponRangeBand.Contact,1,1)},1,Array.Empty<AmmunitionSpec>(),0,0,WeaponModes.Aimed,false,0,0,0,100,new WeaponMaterialSpec("material",1,1,1,1,1));
            var attack=EquipmentFeatures.CombatWeapon(spec).Attack(1);
            Assert.That(attack.HasValue,Is.True);Assert.That(attack.Value.InjuryFraction,Is.Zero);Assert.That(attack.Value.Interval,Is.EqualTo(.7));
            Assert.Throws<ArgumentException>(()=>new CharacterAttack(-.1,1,1));Assert.Throws<ArgumentException>(()=>new CharacterAttack(0,0,1));Assert.Throws<ArgumentException>(()=>new CharacterAttack(double.NaN,1,1));
        }
    }
}
