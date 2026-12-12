using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed partial class DefenseSystem
    {
        private IRaidBoundaryAccess boundaries;
        private readonly Dictionary<(InvaderDefinition kind,bool walls),BoundaryCosts> breachQueries=new();
        internal bool IntersectsBoundaries(in BoundaryBodyQuery query)
        {
            foreach(var actor in incoming)
            {
                if(!actor.Active)continue;
                if(actor.Motion.Active)
                {
                    var motion=actor.Motion.View;
                    if(query.IntersectsBody(motion.X,motion.Y,actor.Kind.Traversal.StandingHeightCells))return true;
                    continue;
                }
                if(actor.Fraction>0 && actor.Path!=null && actor.Step<actor.Path.Steps.Count &&
                    query.IntersectsBodyMovement(actor.Cell,actor.Path.Steps[actor.Step].To,actor.Kind.Traversal.StandingHeightCells))return true;
                actor.Position(out float x,out float y);
                if(query.IntersectsBody(x,y,actor.Kind.Traversal.StandingHeightCells))return true;
            }
            return false;
        }
        internal void ConnectBoundaryCombat(IRaidBoundaryAccess access)
        {
            if(access==null)throw new ArgumentNullException(nameof(access));
            if(boundaries!=null || incoming.Count!=0)throw new InvalidOperationException("Bind boundary combat before admitting raiders.");
            boundaries=access;
        }
        private sealed class BoundaryCosts : IBoundaryPassagePlan
        {
            private readonly Grid grid;
            private readonly IRaidBoundaryAccess access;
            private readonly BoundaryBreachDefinition rule;
            private readonly double speed;
            private readonly bool walls;
            private readonly double workScale;
            internal BoundaryCosts(Grid grid,IRaidBoundaryAccess access,InvaderDefinition kind,bool walls,double movementRate=0,double workScale=1)
            {this.grid=grid;this.access=access;rule=kind.Breach;speed=movementRate>0?movementRate:kind.Speed;this.walls=walls;this.workScale=workScale;}
            public bool TryRead(BoundaryCoord edge,out CellBoundary opened,out long extraCost)
            {
                opened=default;extraCost=0;
                var current=grid.GetBoundary(edge);
                bool door=current.Kind==BoundaryKind.ClosedDoor || current.Kind==BoundaryKind.OpenDoor;
                if(!(door?rule.Doors:current.Kind==BoundaryKind.Wall && walls && rule.Walls) ||
                    !access.TryReadHealth(edge,out double health) || health<=0 || !access.CanBreak(edge))return false;
                double cost=Math.Ceiling(health/rule.Damage)*rule.Interval*100*speed*workScale;
                if(!double.IsFinite(cost) || cost>long.MaxValue)throw new OverflowException("Boundary attack route cost overflow.");
                extraCost=Math.Max(0,(long)Math.Ceiling(cost));
                opened=door?new CellBoundary(BoundaryKind.Open,profile:current.Profile.AsOpening()):new CellBoundary(BoundaryKind.Open);
                return true;
            }
        }
        private BoundaryCosts CostsFor(InvaderDefinition kind,bool walls)
        {
            if(!breachQueries.TryGetValue((kind,walls),out var query))
                breachQueries.Add((kind,walls),query=new BoundaryCosts(grid,boundaries,kind,walls));
            return query;
        }
        private bool CanBreachEntrance(CellCoord entry,InvaderDefinition kind)=>boundaries!=null && kind.Breach!=null &&
            navigation.TryPlanEntrance(entry,kind.Traversal,CostsFor(kind,true),out var obstacle,out _) && obstacle.HasValue;
        private bool TryResolveBreachEntrance(CellCoord hint,InvaderDefinition kind,out CellCoord entry)
        {
            entry=default;
            if(!grid.Contains(hint) || boundaries==null || kind.Breach==null)return false;
            int first=hint.X<grid.Width/2?0:grid.Width-1;
            for(int stage=0;stage<2;stage++)
            {
                bool walls=stage==1;
                if(walls?!kind.Breach.Walls:!kind.Breach.Doors)continue;
                var query=CostsFor(kind,walls);
                for(int side=0;side<2;side++)
                for(int delta=0;delta<grid.Height;delta++)
                for(int direction=0;direction<(delta==0?1:2);direction++)
                {
                    var candidate=new CellCoord(side==0?first:grid.Width-1-first,hint.Y+(direction==0?delta:-delta));
                    if(!navigation.TryPlanEntrance(candidate,kind.Traversal,query,out var obstacle,out _) || !obstacle.HasValue)continue;
                    entry=candidate;return true;
                }
            }
            return false;
        }
        private void AdvanceExteriorBreach(Invader actor,ref double seconds)
        {
            if(boundaries==null || actor.Kind.Breach==null || !navigation.TryPlanEntrance(actor.Entry,InvaderPolicy(actor),
                CostsFor(actor.Kind,true),out var obstacle,out _) || !obstacle.HasValue)return;
            // Walk up to the outside face first. The existing arrival offset remains
            // authoritative for presentation until the landing boundary really opens.
            if(Math.Abs(actor.ArrivalOffset)>1)
            {
                int sign=Math.Sign(actor.ArrivalOffset);
                double approach=actor.ArrivalOffset-sign;
                WorldEntrance.Advance(ref approach,actor.Kind.Speed*characters.Walking(actor.CharacterId)*100/actor.Kind.Traversal.WalkCost,ref seconds);
                actor.ArrivalOffset=sign+approach;
                if(approach!=0)return;
            }
            actor.BreachSeconds+=seconds;seconds=0;
            var rule=actor.Kind.Breach;
            while(actor.BreachSeconds+1e-10>=rule.Interval)
            {
                actor.BreachSeconds=Math.Max(0,actor.BreachSeconds-rule.Interval);
                if(!boundaries.TryDamage(obstacle.Value,rule.Damage,out bool destroyed) || destroyed)
                {actor.BreachSeconds=0;return;}
            }
        }
        private bool TryFindMissionRoute(Invader actor,RaidNotice notice,out CellCoord goal,
            out (PathResult path,int step) route,out BoundaryPassageRoute breach)
        {
            var policy=InvaderPolicy(actor);breach=null;
            if(TryApproach(notice,actor.Cell,policy,out goal,out route))return true;
            if(boundaries==null || actor.Kind.Breach==null)return false;
            // Stages are strict: a long normal route beats any breach, and a door
            // route beats any wall route. Costs choose only within the same stage.
            for(int stage=0;stage<2;stage++)
            {
                bool walls=stage==1;
                if(walls?!actor.Kind.Breach.Walls:!actor.Kind.Breach.Doors)continue;
                TryFindBreachApproach(actor,notice,walls,out breach);
                if(breach!=null){goal=breach.Destination;route=(breach.Approach,0);return true;}
            }
            return false;
        }
        private bool TryFindBreachApproach(Invader actor,RaidNotice notice,bool walls,out BoundaryPassageRoute breach)
        {
            breach=null;
            if(boundaries==null || actor.Kind.Breach==null || (walls?!actor.Kind.Breach.Walls:!actor.Kind.Breach.Doors))return false;
            var policy=InvaderPolicy(actor);var query=CostsFor(actor.Kind,walls);var perimeter=notice.Perimeter;
            for(int face=0;face<perimeter.StandCount;face++)
            {
                var stand=perimeter.Stand(face);
                if(!perimeter.AccessibleFrom(navigation,policy,face,stand) ||
                    !navigation.TryPlanBoundaryPassage(actor.Cell,stand,policy,query,out var candidate) ||
                    breach!=null && candidate.TotalCost>=breach.TotalCost)continue;
                breach=candidate;
            }
            return breach!=null;
        }
        private void PlanRetreatBreach(Invader actor)
        {
            if(boundaries==null || actor.Kind.Breach==null)return;
            long links=navigation.GetTraversalRevision(InvaderPolicy(actor));
            if(actor.ApproachCheckedAt==grid.Revision && actor.BreachLinks==links)return;
            actor.ApproachCheckedAt=grid.Revision;actor.BreachLinks=links;
            for(int stage=0;stage<2;stage++)
            {
                bool walls=stage==1;
                if(walls?!actor.Kind.Breach.Walls:!actor.Kind.Breach.Doors)continue;
                if(!navigation.TryPlanBoundaryPassage(actor.Cell,actor.Entry,InvaderPolicy(actor),CostsFor(actor.Kind,walls),out var breach))continue;
                InstallMissionRoute(actor,actor.Entry,(breach.Approach,0),breach);return;
            }
        }
        private void InstallMissionRoute(Invader actor,CellCoord goal,(PathResult path,int step) route,BoundaryPassageRoute breach)
        {
            bool same=actor.Breach!=null && breach!=null && actor.Breach.Obstacle.Equals(breach.Obstacle);
            actor.Goal=goal;ReplaceRoute(actor,route);actor.Breach=breach;actor.BreachGrid=grid.Revision;
            actor.BreachLinks=navigation.GetTraversalRevision(InvaderPolicy(actor));
            if(!same)actor.BreachSeconds=0;
            actor.BlockedGrid=actor.BlockedLinks=-1;
        }
        private static CellCoord BreachApproach(BoundaryPassageRoute breach)=>breach.Approach.Steps.Count==0?
            breach.Approach.Start:breach.Approach.Steps[breach.Approach.Steps.Count-1].To;
        private void AdvanceBreach(int index,double seconds)
        {
            var actor=incoming[index];
            if(actor.Cell!=BreachApproach(actor.Breach) || TraversalInProgress(actor)){Move(index,seconds);return;}
            var obstacle=actor.Breach.Obstacle;
            if(!boundaries.TryReadHealth(obstacle,out double health) || health<=0 || !boundaries.CanBreak(obstacle))
            {actor.Breach=null;actor.BreachSeconds=0;actor.ApproachCheckedAt=-1;InvalidateRoute(actor);return;}
            actor.BreachSeconds+=seconds;
            var rule=actor.Kind.Breach;
            while(actor.BreachSeconds+1e-10>=rule.Interval)
            {
                actor.BreachSeconds=Math.Max(0,actor.BreachSeconds-rule.Interval);
                bool struck=boundaries.TryDamage(obstacle,rule.Damage,out bool destroyed);
                if(struck)ObserveBlockade(actor,obstacle,destroyed);
                if(!struck || destroyed)
                {actor.Breach=null;actor.BreachSeconds=0;actor.ApproachCheckedAt=-1;InvalidateRoute(actor);return;}
            }
        }
    }
}
