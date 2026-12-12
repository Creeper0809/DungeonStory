using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Residents;
namespace DungeonStory.World.Equipment
{
    [Serializable] public sealed class SavedGuardFacing { public string actor;public double x,y; }
    public sealed partial class EquipmentRuntime
    {
        public void FaceGuard(string actor,double x,double y)=>wardrobe.FaceGuard(actor,x,y);
        public bool TryBlockProjectile(WeaponEngagement engagement,WeaponDamage damage)=>wardrobe.TryBlockProjectile(engagement,damage);
        public bool TryCorrodeArmor(string actor,double fraction)=>wardrobe.TryCorrodeArmor(actor,fraction);
    }
    internal sealed partial class EquipmentWardrobe
    {
        private readonly Dictionary<string,(double x,double y)> guardFacing=new(StringComparer.Ordinal);
        internal void FaceGuard(string actor,double x,double y)
        {
            double length=Math.Sqrt(x*x+y*y);if(actor==null||!double.IsFinite(length)||length<=0)return;
            bool shield=false;foreach(var item in ReadLoadout(actor))foreach(var feature in item.Definition.Features)if(feature.ProjectileShield!=null)shield=true;
            if(!shield){guardFacing.Remove(actor);return;}
            guardFacing[actor]=(x/length,y/length);
        }
        internal bool TryBlockProjectile(WeaponEngagement engagement,WeaponDamage damage)
        {
            if(!guardFacing.TryGetValue(engagement.Defender,out var facing))return false;
            foreach(var item in ReadLoadout(engagement.Defender))
            {
                if(!item.Usable)continue;
                foreach(var feature in item.Definition.Features)
                {
                    var shield=feature.ProjectileShield;
                    if(shield==null || !shield.Covers(facing.x,facing.y,engagement.FromX-engagement.ToX,engagement.FromY-engagement.ToY))continue;
                    bool stops=damage.Amount<=shield.MaximumImpact*item.Condition;
                    double wear=Math.Min(1,damage.Amount*shield.WearPerImpact);
                    if(wear>0 && !items.TryWear(item.Instance,wear))throw new InvalidOperationException("Lost equipped shield during projectile interception.");
                    if(stops)return true;
                }
            }
            return false;
        }
        internal bool TryCorrodeArmor(string actor,double fraction)
        {
            if(actor==null||!double.IsFinite(fraction)||fraction<0||fraction>1)return false;
            if(fraction==0)return true;
            foreach(var item in ReadLoadout(actor))
            {
                if(item.Condition<=0)continue;
                bool protection=false;
                foreach(var feature in item.Definition.Features)
                    if(feature.ProjectileShield!=null || feature.Protect(1,1)<1 || feature.ImpactWear(1)>0 || feature.Defense(BodyDamageKind.Slash)>0 || feature.Defense(BodyDamageKind.Pierce)>0 || feature.Defense(BodyDamageKind.Blunt)>0)protection=true;
                if(protection && !items.TryWear(item.Instance,fraction))throw new InvalidOperationException("Lost equipped protection during corrosion.");
            }
            return true;
        }
        private SavedGuardFacing[] CaptureGuardFacing()
        {var rows=new List<SavedGuardFacing>();foreach(var pair in guardFacing){bool shield=false;foreach(var item in ReadLoadout(pair.Key))foreach(var feature in item.Definition.Features)if(feature.ProjectileShield!=null)shield=true;if(shield)rows.Add(new(){actor=pair.Key,x=pair.Value.x,y=pair.Value.y});}return rows.ToArray();}
        private Dictionary<string,(double x,double y)> ValidateGuardFacing(SavedGuardFacing[] rows)
        {
            var result=new Dictionary<string,(double x,double y)>(StringComparer.Ordinal);
            foreach(var row in rows??Array.Empty<SavedGuardFacing>())
            {if(row==null||string.IsNullOrWhiteSpace(row.actor)||!double.IsFinite(row.x)||!double.IsFinite(row.y)||Math.Abs(row.x*row.x+row.y*row.y-1)>1e-6||!result.TryAdd(row.actor,(row.x,row.y)))throw new ArgumentException("Invalid saved projectile guard facing.");}
            return result;
        }
    }
}
