using System;
namespace DungeonStory.World.Combat
{
    public sealed class ProjectileShieldDefinition
    {
        public double HalfArcCosine { get; }
        public double MinimumDistance { get; }
        public double MaximumDistance { get; }
        public double MaximumImpact { get; }
        public double WearPerImpact { get; }
        public ProjectileShieldDefinition(double arcDegrees,double minimumDistance,double maximumDistance,double maximumImpact,double wearPerImpact)
        {
            if(!double.IsFinite(arcDegrees)||arcDegrees<=0||arcDegrees>180 || !double.IsFinite(minimumDistance)||minimumDistance<0 ||
                !double.IsFinite(maximumDistance)||maximumDistance<=minimumDistance || !double.IsFinite(maximumImpact)||maximumImpact<=0 || !double.IsFinite(wearPerImpact)||wearPerImpact<0)
                throw new ArgumentException("Invalid projectile shield definition.");
            HalfArcCosine=Math.Cos(arcDegrees*Math.PI/360);MinimumDistance=minimumDistance;MaximumDistance=maximumDistance;MaximumImpact=maximumImpact;WearPerImpact=wearPerImpact;
        }
        public bool Covers(double facingX,double facingY,double incomingX,double incomingY)
        {
            double facing=facingX*facingX+facingY*facingY,distance=incomingX*incomingX+incomingY*incomingY;
            if(!double.IsFinite(facing)||!double.IsFinite(distance)||facing<=0||distance<=0||distance<MinimumDistance*MinimumDistance||distance>MaximumDistance*MaximumDistance)return false;
            return (facingX*incomingX+facingY*incomingY)/Math.Sqrt(facing*distance)+1e-12>=HalfArcCosine;
        }
    }
    public interface IWeaponProjectileDefense
    {
        void Face(string actor,double x,double y);
        bool TryBlockProjectile(WeaponEngagement engagement,WeaponDamage damage);
    }
}
