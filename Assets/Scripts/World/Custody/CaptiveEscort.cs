using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // A prison place is already reserved. Topology edits can suspend the journey without releasing custody.
    internal sealed class CaptiveEscort
    {
        private static readonly TraversalPolicy captivePolicy = new(canOpenDoors: false);
        // Until a carrier is chosen, check physical connectivity. Assignment checks the actual worker's access.
        private static readonly TraversalPolicy possibleCarrier = new(canSwim: true, access: uint.MaxValue);
        private TraversalPolicy policy = captivePolicy;
        private TraversalPolicy guardPolicy, groupPolicy;
        private bool needsCarrier;
        internal ICustodyGuard Guard { get; private set; }
        internal bool Together { get; private set; }
        internal bool AwaitingManual { get; private set; }
        internal double RetryAfter;
        private readonly IPrisonPlace site;
        private PathResult route;
        private int step;
        private double elapsed, duration;
        private long lastGrid = -1, lastLinks = -1, lastEnvironment = -1;
        internal bool Blocked { get; private set; }

        internal CaptiveEscort(IPrisonPlace site, bool needsCarrier)
        {
            this.site = site;
            this.needsCarrier = needsCarrier;
            policy = groupPolicy = UnassignedPolicy;
        }

        private TraversalPolicy UnassignedPolicy => needsCarrier ? possibleCarrier : captivePolicy;
        private TraversalPolicy DeliveryPolicy(TraversalPolicy worker) => needsCarrier ? worker : SharedPolicy(worker);

        internal void SetCarrierNeeded(bool needed)
        {
            if (needsCarrier == needed) return;
            needsCarrier = needed;
            guardPolicy = Guard?.Policy;
            policy = groupPolicy = Guard == null ? UnassignedPolicy : DeliveryPolicy(guardPolicy);
            // Recheck the current edge under the new policy before advancing either actor.
            lastGrid = lastLinks = lastEnvironment = -1;
            RetryAfter = 0;
        }

        internal void Assign(ICustodyGuard guard, bool together)
        {
            Guard = guard;
            Together = together;
            AwaitingManual = false;
            guardPolicy = guard.Policy;
            policy = groupPolicy = DeliveryPolicy(guardPolicy);
            ResetRoute();
        }

        internal void Release(bool manual)
        {
            Guard?.Release();
            Guard = null;
            Together = false;
            AwaitingManual = manual;
            guardPolicy = null;
            policy = groupPolicy = UnassignedPolicy;
            RetryAfter = 0;
            ResetRoute();
        }

        private void ResetRoute()
        {
            route = null;
            elapsed = duration = 0;
            lastGrid = lastLinks = lastEnvironment = -1;
            Blocked = false;
        }

        internal void Meet() => Together = true;

        private static TraversalPolicy SharedPolicy(TraversalPolicy worker) =>
            new TraversalPolicy(canOpenDoors: false, canSwim: false, allowedKinds: worker.AllowedKinds,
                access: 0, walkCost: worker.WalkCost, doorCost: worker.DoorCost,
                environmentCosts: worker.EnvironmentCosts.ToArray(), environmentLimits: worker.EnvironmentLimits.ToArray(),
                canStepLedges: worker.CanStepLedges, minimumLedgeWalking: worker.MinimumLedgeWalking);

        private PathResult FindRoute(CellCoord cell, NavigationService navigation, TraversalPolicy group)
        {
            return site.FindApproach(cell, navigation, group);
        }

        internal bool CanDeliver(TraversalPolicy worker, CellCoord pickup, NavigationService navigation) =>
            FindRoute(pickup, navigation, DeliveryPolicy(worker)).Status == PathStatus.Success;

        internal bool Plan(CellCoord cell, Spatial.Grid grid, NavigationService navigation, long environmentRevision)
        {
            route = FindRoute(cell, navigation, policy);
            step = 0;
            elapsed = duration = 0;
            lastGrid = grid.Revision;
            lastLinks = navigation.GetTraversalRevision(policy);
            lastEnvironment = policy.EnvironmentLimits.Length == 0 ? 0 : environmentRevision;
            Blocked = route.Status != PathStatus.Success;
            return !Blocked;
        }

        internal (float x, float y) Position(CellCoord cell)
        {
            if (duration <= 0 || route == null || step >= route.Steps.Count) return (cell.X, cell.Y);
            var edge = route.Steps[step];
            var next = edge.To;
            double fraction = edge.PositionFraction(elapsed / duration);
            return ((float)(cell.X + (next.X - cell.X) * fraction),
                (float)(cell.Y + (next.Y - cell.Y) * fraction + edge.PositionLift(elapsed / duration)));
        }

        internal void ContinueSharedStep(CaptiveEscort previous)
        {
            RetryAfter = previous.RetryAfter;
            AwaitingManual = previous.AwaitingManual;
            if (previous.elapsed <= 0 || route.Steps.Count == 0) { Guard?.ClearSharedStep(); return; }
            var current = previous.route.Steps[previous.step];
            var first = route.Steps[0];
            if (first.To != current.To || first.Link != current.Link) { Guard?.ClearSharedStep(); return; }
            elapsed = previous.elapsed;
            duration = previous.duration;
        }

        internal bool Advance(ref CellCoord cell, ref double remaining, double walking, Spatial.Grid grid, NavigationService navigation, long environmentRevision,
            string characterId, Action<string, CellCoord, CellCoord> moved, Func<string, bool> isDowned, Func<string, double> readWalking)
        {
            while (true)
            {
                var guard = Guard; if (guard == null) return false;
                var currentGuardPolicy = guard.Policy;
                if (!ReferenceEquals(guardPolicy, currentGuardPolicy))
                {
                    guardPolicy = currentGuardPolicy;
                    groupPolicy = DeliveryPolicy(guardPolicy);
                }
                double groupWalking = Math.Min(walking, guard.Walking);
                if (!needsCarrier) groupWalking = Math.Min(groupWalking, readWalking(characterId));
                var currentPolicy = groupPolicy.ForMobility(groupWalking);
                if (!ReferenceEquals(currentPolicy, policy))
                {
                    policy = currentPolicy;
                    guard.ClearSharedStep();
                    ResetRoute();
                }
                long currentEnvironment = policy.EnvironmentLimits.Length == 0 ? 0 : environmentRevision;
                if (route == null || route.Status != PathStatus.Success)
                {
                    if (lastGrid == grid.Revision && lastLinks == navigation.GetTraversalRevision(policy) && lastEnvironment == currentEnvironment ||
                        !Plan(cell, grid, navigation, currentEnvironment)) return false;
                }
                if (step >= route.Steps.Count) return true;
                var edge = route.Steps[step];
                if (duration == 0 || lastGrid != grid.Revision || lastLinks != navigation.GetTraversalRevision(policy) || lastEnvironment != currentEnvironment)
                {
                    double priorDuration = duration;
                    if (!TraversalProgress.TryReadDuration(navigation, edge, policy, ref duration, refreshDuration: true))
                    {
                        Guard.ClearSharedStep();
                        if (!Plan(cell, grid, navigation, currentEnvironment)) return false;
                        continue;
                    }
                    if (priorDuration > 0) elapsed *= duration / priorDuration;
                    lastGrid = grid.Revision;
                    lastLinks = navigation.GetTraversalRevision(policy);
                    lastEnvironment = currentEnvironment;
                }
                if (!needsCarrier && isDowned(characterId)) return false;
                double rate = edge.UsesWalkingSpeed ? groupWalking : 1;
                Blocked = !(rate > 0);
                if (Blocked) return false;
                bool complete = TraversalProgress.Advance(duration, rate, ref elapsed, ref remaining);
                if (!guard.FollowStep(edge, (float)Math.Min(1, elapsed / duration), complete))
                {
                    Guard.ClearSharedStep();
                    ResetRoute();
                    Blocked = true;
                    return false;
                }
                if (!complete) return false;
                var previous = cell; cell = edge.To;
                step++;
                elapsed = duration = 0;
                if (previous != cell) moved(characterId, previous, cell);
                if (!needsCarrier && isDowned(characterId)) return false;
            }
        }
    }
}
