using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using ConstructionSite = DungeonStory.World.Construction.ConstructionSite<DungeonStory.World.Construction.IConstructionBlueprint>;

namespace DungeonStory.World.Construction
{
    // Extends the existing site lifecycle; hauling and labour stay in their original engine.
    internal sealed class ConstructionMaintenance
    {
        private readonly ConstructionSystem construction;
        private readonly IFacilityMaintenance facilities;
        private readonly Dictionary<ConstructionSite, FacilityWorkReservation> work = new();
        private readonly List<ConstructionSite> invalid = new();
        internal ConstructionMaintenance(ConstructionSystem construction, IFacilityMaintenance facilities)
        { this.construction = construction; this.facilities = facilities; }
        internal bool TryRequest(string id, ConstructionProjectKind kind, out string reason)
        {
            if (facilities == null) { reason = "시설 복구 작업이 연결되지 않았습니다."; return false; }
            if (construction.OwnsSiteId(id)) { reason = "기존 작업과 남은 자재 회수를 먼저 마쳐야 합니다."; return false; }
            if (!facilities.TryBegin(id, kind, 0, out var reservation, out reason)) return false;
            try
            {
                var site = new ConstructionSite(id, reservation.Cell, reservation.Definition, reservation.Rotation,
                    inventory => construction.BindStorage?.Invoke(inventory, id, reservation.Cell, null),
                    reservation.Specification, kind, reservation.RepairPoints, reservation.Priority);
                work.Add(site, reservation);
                construction.RegisterSite(site); return true;
            }
            catch { reservation.Release(); throw; }
        }
        internal BuildSpecification Recreate(FacilityDefinition definition, ConstructionProjectKind kind, double points) =>
            facilities?.RecreateSpecification(definition, kind, points) ?? throw new ArgumentException("Missing facility restoration integration.");
        internal void Restore(ConstructionSite site)
        {
            if (site.IsCancelled) return;
            if (facilities == null || !facilities.TryBegin(site.Id, site.Kind, site.RepairPoints, out var reservation, out var reason, restoring: true) ||
                !ReferenceEquals(reservation.Definition, site.Definition) || reservation.Cell != site.Cell || reservation.Rotation != site.Rotation)
                throw new ArgumentException("Invalid saved facility restoration target: " + site.Id);
            work.Add(site, reservation);
        }
        internal bool CanProgress(ConstructionSite site) => site.Kind == ConstructionProjectKind.Build ||
            work.TryGetValue(site, out var reservation) && reservation.CanProgress;
        internal bool TryFinish(ConstructionSite site) => work.TryGetValue(site, out var reservation) &&
            reservation.TryFinish(construction.Ground.TryDrop, out _);
        internal void Forget(ConstructionSite site)
        {
            if (!work.Remove(site, out var reservation)) return;
            // Successful completion has consumed the permit; cancellation still owns it.
            if (site.IsCancelled) reservation.Release();
        }
        internal void Reconcile()
        {
            if (facilities == null) return;
            foreach (var pair in work)
            {
                if (!pair.Value.IsCurrent) invalid.Add(pair.Key);
                else if (pair.Key.Priority != pair.Value.Priority) construction.Reprioritize(pair.Key, pair.Value.Priority);
            }
            foreach (var site in invalid)
                if (!construction.TryCancel(site.Id, out var reason))
                    throw new InvalidOperationException("Cannot cancel invalid restoration: " + site.Id + ": " + reason);
            invalid.Clear();
        }
        internal void Advance()
        {
            if (facilities == null) return;
            Reconcile();
            for (int i = 0; i < facilities.AutomaticCount; i++)
            {
                string id = facilities.ReadAutomatic(i);
                if (!construction.OwnsSiteId(id)) TryRequest(id, ConstructionProjectKind.Repair, out _);
            }
        }
    }
}
