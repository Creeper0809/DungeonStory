using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Navigation
{
    public sealed class ForcedMotionProfile
    {
        private readonly double[] velocitySamples;
        private readonly double maximumSpecificImpulse;
        // Input: impulse per kilogram (cell/s). Output: velocity change (cell/s).
        public double VelocityChange(double specificImpulse)
        {
            if(!double.IsFinite(specificImpulse) || specificImpulse<0)throw new ArgumentOutOfRangeException(nameof(specificImpulse));
            if(velocitySamples==null)return specificImpulse;
            int last=velocitySamples.Length-1;
            if(specificImpulse>=maximumSpecificImpulse)
            {
                double rise=velocitySamples[last]-velocitySamples[last-1];
                if(rise==0)return velocitySamples[last];
                return velocitySamples[last]+(specificImpulse-maximumSpecificImpulse)*(rise/(maximumSpecificImpulse/last));
            }
            double position=specificImpulse/maximumSpecificImpulse*last;
            int index=Math.Min(last-1,(int)position);double fraction=position-index;
            return velocitySamples[index]+(velocitySamples[index+1]-velocitySamples[index])*fraction;
        }
        public double WaterCushionHeightPerDepth { get; }
        public double WaterVelocityRetention { get; }
        public double LandingInjury(double fallenHeight,double waterDepth=0)
        {
            if(!double.IsFinite(fallenHeight)||fallenHeight<0||!double.IsFinite(waterDepth)||waterDepth<0)throw new ArgumentOutOfRangeException(nameof(fallenHeight));
            return Math.Min(MaximumInjury,Math.Max(0,fallenHeight-SafeFallHeight-waterDepth*WaterCushionHeightPerDepth)*InjuryPerCell);
        }
        public double Gravity { get; }
        public double TerminalSpeed { get; }
        public double Friction { get; }
        public double IceFrictionMultiplier { get; }
        public double SurfaceFriction(double iceCoverage)
        {
            if(!double.IsFinite(iceCoverage)||iceCoverage<0||iceCoverage>1)throw new ArgumentOutOfRangeException(nameof(iceCoverage));
            return Friction*(1-iceCoverage*(1-IceFrictionMultiplier));
        }
        public double SafeFallHeight { get; }
        public double InjuryPerCell { get; }
        public double MaximumInjury { get; }
        public ForcedMotionProfile(double gravity, double terminalSpeed, double friction, double safeFallHeight, double injuryPerCell, double maximumInjury,double maximumSpecificImpulse=1,double[] velocitySamples=null,double waterCushionHeightPerDepth=2,double waterVelocityRetention=.25,double iceFrictionMultiplier=.1)
        {
            if (!double.IsFinite(gravity) || gravity <= 0 || !double.IsFinite(terminalSpeed) || terminalSpeed <= 0 ||
                !double.IsFinite(friction) || friction <= 0 || !double.IsFinite(safeFallHeight) || safeFallHeight < 0 ||
                !double.IsFinite(injuryPerCell) || injuryPerCell < 0 || !double.IsFinite(maximumInjury) || maximumInjury < 0 || maximumInjury > 1)
                throw new ArgumentException("Invalid forced motion profile.");
            if(!double.IsFinite(maximumSpecificImpulse) || maximumSpecificImpulse<=0)throw new ArgumentException("Invalid impulse curve domain.");
            this.maximumSpecificImpulse=maximumSpecificImpulse;
            if(velocitySamples!=null)
            {
                if(velocitySamples.Length<2 || velocitySamples[0]!=0)throw new ArgumentException("The impulse curve must begin at zero velocity.");
                this.velocitySamples=(double[])velocitySamples.Clone();
                for(int i=0;i<velocitySamples.Length;i++)
                    if(!double.IsFinite(velocitySamples[i]) || velocitySamples[i]<0 || i>0 && velocitySamples[i]<velocitySamples[i-1])
                        throw new ArgumentException("Impulse velocity samples must be finite, nonnegative and nondecreasing.");
            }
            if(!double.IsFinite(waterCushionHeightPerDepth)||waterCushionHeightPerDepth<0 || !double.IsFinite(waterVelocityRetention)||waterVelocityRetention<=0||waterVelocityRetention>1)
                throw new ArgumentException("Invalid water landing profile.");
            WaterCushionHeightPerDepth=waterCushionHeightPerDepth;WaterVelocityRetention=waterVelocityRetention;
            if(!double.IsFinite(iceFrictionMultiplier)||iceFrictionMultiplier<=0||iceFrictionMultiplier>1)throw new ArgumentException("Invalid ice friction multiplier.");
            IceFrictionMultiplier=iceFrictionMultiplier;
            Gravity=gravity; TerminalSpeed=terminalSpeed; Friction=friction; SafeFallHeight=safeFallHeight; InjuryPerCell=injuryPerCell; MaximumInjury=maximumInjury;
        }
    }
    [Serializable] public sealed class SavedForcedMotion
    {
        public bool active, falling, waterLandingApplied;
        public double x, y, velocityX, velocityY, fallHeight;
    }
    public readonly struct ForcedMotionView
    {
        public bool Active { get; }
        public double X { get; }
        public double Y { get; }
        internal ForcedMotionView(bool active,double x,double y) { Active=active;X=x;Y=y; }
    }
    // Each movement owner keeps one instance; navigation only supplies collision facts.
    public sealed class ForcedMotionState
    {
        private bool active, falling, waterLandingApplied;
        private double x,y,vx,vy,fallHeight;
        public bool Active => active;
        public ForcedMotionView View => new(active,x,y);
        public static CellCoord AnchorAt(double currentX,double currentY)
        {
            if(!double.IsFinite(currentX)||!double.IsFinite(currentY)||currentX<int.MinValue+.5||currentX>int.MaxValue-.5||currentY<int.MinValue||currentY>int.MaxValue)
                throw new ArgumentException("Invalid physical motion anchor.");
            return new CellCoord((int)Math.Floor(currentX+.5),(int)Math.Floor(currentY));
        }
        public void BeginAt(double currentX,double currentY,Action<CellCoord> entered=null)
        {
            var anchor=AnchorAt(currentX,currentY);
            active=true;falling=waterLandingApplied=false;x=currentX;y=currentY;vx=vy=fallHeight=0;
            entered?.Invoke(anchor);
        }
        // A removed physical link hands its current body position to gravity, not its old departure cell.
        public bool TryDetachTraversal(TraversalStep step,double progress,Action<CellCoord> entered)
        {
            if(entered==null)throw new ArgumentNullException(nameof(entered));
            if(active||step.Link==null||step.Kind!=TraversalKind.Stairs||!double.IsFinite(progress)||progress<=0||progress>=1)return false;
            double fraction=step.PositionFraction(progress);
            double currentX=step.From.X+(step.To.X-step.From.X)*fraction;
            double currentY=step.From.Y+(step.To.Y-step.From.Y)*fraction+step.PositionLift(progress);
            var anchor=AnchorAt(currentX,currentY);
            BeginAt(currentX,currentY);
            entered(anchor);
            return true;
        }
        public bool TryApplyImpulse(double directionX,double directionY,double magnitude,double mass,double resistance,double currentX,double currentY,ForcedMotionProfile profile=null,Action<CellCoord> entered=null)
        {
            if (!double.IsFinite(directionX) || !double.IsFinite(directionY) || !double.IsFinite(magnitude) || magnitude<=0 ||
                !double.IsFinite(mass) || mass<=0 || !double.IsFinite(resistance) || resistance<0 || resistance>=1 ||
                !double.IsFinite(currentX) || !double.IsFinite(currentY) || currentX<int.MinValue+.5 || currentX>int.MaxValue-.5 || currentY<int.MinValue || currentY>int.MaxValue) return false;
            double length=Math.Sqrt(directionX*directionX+directionY*directionY);
            if (!double.IsFinite(length) || length<=0) return false;
            double specificImpulse=magnitude*(1-resistance)/mass;
            if(!double.IsFinite(specificImpulse))return false;
            double speed=profile==null?specificImpulse:profile.VelocityChange(specificImpulse);
            double nextX=vx+directionX/length*speed,nextY=vy+directionY/length*speed;
            if(!double.IsFinite(nextX) || !double.IsFinite(nextY))return false;
            if(!active) {x=currentX;y=currentY;}
            vx=nextX;vy=nextY;active=true;
            entered?.Invoke(AnchorAt(x,y));
            return true;
        }
        public bool Advance(NavigationService navigation,TraversalPolicy policy,ForcedMotionProfile profile,CellCoord cell,double seconds,
            Action<CellCoord> entered,Action<double> landed,double? currentX=null,double? currentY=null,Func<CellCoord,double> iceCoverage=null)
        {
            if(profile==null)return false;
            if(!double.IsFinite(seconds) || seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            if(!active)
            {
                if(navigation.HasMotionSupport(cell,policy))return false;
                x=currentX??cell.X;y=currentY??cell.Y;active=true;
            }
            if(entered==null)throw new ArgumentNullException(nameof(entered));
            var initialAnchor=AnchorAt(x,y);
            if(initialAnchor!=cell){cell=initialAnchor;entered(cell);}
            bool consumed=active;
            if(!falling && !navigation.HasMotionSupport(cell,policy) && navigation.IsInsideForcedMedium(x,y))waterLandingApplied=true;
            while(seconds>1e-9)
            {
                double speed=Math.Max(1,Math.Max(Math.Abs(vx),Math.Max(Math.Abs(vy),Math.Sqrt(profile.Gravity))));
                double dt=Math.Min(seconds,Math.Min(1.0/60,.15/speed));seconds-=dt;
                bool supported=Math.Abs(y-cell.Y)<1e-7 && navigation.HasMotionSupport(cell,policy);
                if(vy>0 && !navigation.CanFitForcedBody(x,y+Math.Min(.000001,vy*dt),policy))vy=0;
                if(!supported || vy>0)
                {
                    falling=true;
                    double terminal=profile.TerminalSpeed*(navigation.IsInsideForcedMedium(x,y)?profile.WaterVelocityRetention:1);
                    vy=Math.Max(-terminal,vy-profile.Gravity*dt);
                }
                else vy=0;
                double nx=x+vx*dt;
                if(navigation.CanSweepForcedHorizontal(x,nx,y,policy))x=nx;
                else{vx=0;x=Math.Clamp(nx,cell.X-.499999,cell.X+.499999);}
                var horizontal=AnchorAt(x,y);if(horizontal!=cell){cell=horizontal;entered(cell);}
                if(waterLandingApplied && !navigation.IsInsideForcedMedium(x,y) &&
                    !navigation.TryReadForcedWaterLanding(x,y+.000001,y-.000001,out _,out _))
                {waterLandingApplied=false;fallHeight=0;}
                double ny=y+vy*dt;
                if(falling && !waterLandingApplied && vy<0 && navigation.TryReadForcedWaterLanding(x,y,ny,out double surface,out double depth))
                {
                    fallHeight+=Math.Max(0,y-surface);y=surface;waterLandingApplied=true;
                    var contact=AnchorAt(x,y);if(contact!=cell){cell=contact;entered(cell);}
                    vx*=profile.WaterVelocityRetention;vy*=profile.WaterVelocityRetention;
                    ny=surface+(ny-surface)*profile.WaterVelocityRetention;
                    landed?.Invoke(profile.LandingInjury(fallHeight,depth));
                }
                bool groundLanding=(vy<0 && ny<=cell.Y+1e-9 || falling && vy<=0 && Math.Abs(y-cell.Y)<1e-7) && navigation.HasMotionSupport(cell,policy);
                if(groundLanding)
                {
                    fallHeight+=Math.Max(0,y-cell.Y);y=cell.Y;vy=0;
                    if(falling && !waterLandingApplied)landed?.Invoke(profile.LandingInjury(fallHeight));
                    falling=waterLandingApplied=false;fallHeight=0;
                }
                else
                {
                    if(!navigation.CanFitForcedBody(x,ny,policy) && (vy>=0 || navigation.CanFitForcedBody(x,y,policy)))
                    {
                        if(vy>0)ny=Math.Max(y,Math.Ceiling(y+policy.StandingHeightCells-1e-9)-policy.StandingHeightCells);
                        else ny=y;
                        vy=0;
                    }
                    if(vy<0)fallHeight+=Math.Max(0,y-ny);
                    y=ny;
                }
                var anchor=AnchorAt(x,y);if(anchor!=cell){cell=anchor;entered(cell);}
                if(navigation.HasMotionSupport(cell,policy) && Math.Abs(y-cell.Y)<1e-7)
                {
                    double friction=profile.SurfaceFriction(iceCoverage?.Invoke(cell)??0);
                    double drag=friction*dt;
                    vx=Math.Sign(vx)*Math.Max(0,Math.Abs(vx)-drag);
                    if(vx==0 && vy==0 && !falling)
                    {
                        x+=Math.Clamp(cell.X-x,-friction*dt,friction*dt);
                        if(Math.Abs(x-cell.X)<1e-9){x=cell.X;active=false;break;}
                    }
                }
            }
            return consumed;
        }
        public SavedForcedMotion Capture()=>!active?null:new SavedForcedMotion{active=true,falling=falling,waterLandingApplied=waterLandingApplied,x=x,y=y,velocityX=vx,velocityY=vy,fallHeight=fallHeight};
        public void Restore(SavedForcedMotion saved,CellCoord cell)
        {
            if (saved == null || !saved.active)
            {
                // JsonUtility materializes a null nested record as an empty object.
                if (saved != null && (saved.falling || saved.waterLandingApplied || saved.x != 0 || saved.y != 0 || saved.velocityX != 0 || saved.velocityY != 0 || saved.fallHeight != 0))
                    throw new ArgumentException("Inactive forced motion contains active state.");
                active = falling = waterLandingApplied = false; x = cell.X; y = cell.Y; vx = vy = fallHeight = 0; return;
            }
            if(!double.IsFinite(saved.x) || !double.IsFinite(saved.y) || !double.IsFinite(saved.velocityX) ||
                !double.IsFinite(saved.velocityY) || !double.IsFinite(saved.fallHeight) || saved.fallHeight<0 ||
                Math.Abs(saved.x-cell.X)>1.000001 || saved.y<cell.Y-1.000001 || saved.y>cell.Y+1.000001)
                throw new ArgumentException("Invalid saved forced motion.");
            active=true;falling=saved.falling;waterLandingApplied=saved.waterLandingApplied;x=saved.x;y=saved.y;vx=saved.velocityX;vy=saved.velocityY;fallHeight=saved.fallHeight;
        }
    }
}
