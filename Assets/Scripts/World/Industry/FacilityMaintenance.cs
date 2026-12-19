using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    // Issued only to the construction owner; copies share the same single-use permit.
    public readonly struct FacilityWorkReservation
    {
        private readonly FacilityMaintenance owner;
        internal readonly FacilityNode Node;
        internal readonly long Serial;
        public string Id => Node.Id;
        public FacilityDefinition Definition => Node.Definition;
        public CellCoord Cell => Node.Cell;
        public int Rotation => Node.Rotation;
        public ConstructionProjectKind Kind { get; }
        public double RepairPoints { get; }
        public BuildSpecification Specification { get; }
        public int Priority => Node.RepairPriority;
        public bool IsCurrent => owner != null && owner.IsCurrent(this);
        public bool CanProgress => owner != null && owner.CanProgress(this);
        internal FacilityWorkReservation(FacilityMaintenance owner, FacilityNode node, long serial,
            ConstructionProjectKind kind, double points, BuildSpecification specification)
        { this.owner = owner; Node = node; Serial = serial; Kind = kind; RepairPoints = points; Specification = specification; }
        public bool TryFinish(Func<CellCoord, string, int, StockReservation, bool> recover, out string reason)
        {
            if (owner != null) return owner.TryFinish(this, recover, out reason);
            reason = "시설 복구 예약이 없습니다."; return false;
        }
        public void Release()
        {
            if (owner == null) throw new InvalidOperationException("Missing facility work reservation.");
            owner.Release(this);
        }
    }

    public interface IFacilityMaintenance
    {
        int AutomaticCount { get; }
        string ReadAutomatic(int index);
        bool TryBegin(string id, ConstructionProjectKind kind, double savedRepairPoints, out FacilityWorkReservation work, out string reason, bool restoring = false);
        BuildSpecification RecreateSpecification(FacilityDefinition definition, ConstructionProjectKind kind, double repairPoints);
    }

    // Owns facility permission/lifetime. Materials, workers and work progress remain in Construction.
    internal sealed class FacilityMaintenance : IFacilityMaintenance
    {
        private readonly FacilitySystem facilities;
        private readonly Dictionary<string, FacilityWorkReservation> active = new(StringComparer.Ordinal);
        private readonly List<FacilityNode> automatic = new();
        private long serial;
        private Func<string, bool> occupied;
        internal FacilityMaintenance(FacilitySystem facilities) => this.facilities = facilities;
        internal void BindOccupancy(Func<string, bool> query)
        {
            if (query == null || occupied != null || active.Count != 0) throw new InvalidOperationException("Bind facility occupancy once before restoration work.");
            occupied = query;
        }
        public int AutomaticCount => automatic.Count;
        public string ReadAutomatic(int index) => automatic[index].Id;
        internal bool HasWork(string id) => active.ContainsKey(id);
        internal void Changed(FacilityNode node)
        {
            bool eligible = node.AutomaticRepair && !node.Ruined && node.Definition.Durability != null && node.Durability < node.Definition.Durability.Capacity;
            int index = automatic.IndexOf(node);
            if (eligible && index < 0) automatic.Add(node);
            else if (!eligible && index >= 0) automatic.RemoveAt(index);
        }
        internal void Removed(FacilityNode node) => automatic.Remove(node);
        public BuildSpecification RecreateSpecification(FacilityDefinition definition, ConstructionProjectKind kind, double repairPoints)
        {
            var durability = definition?.Durability ?? throw new ArgumentException("Facility has no repair definition.");
            return kind switch {
                ConstructionProjectKind.Repair when double.IsFinite(repairPoints) && repairPoints > 0 && repairPoints <= durability.Capacity =>
                    (durability.Repair ?? definition.Construction).ForFraction(repairPoints / durability.Capacity),
                ConstructionProjectKind.Rebuild when repairPoints == 0 => definition.Construction.WithPreparation("clear-ruins", durability.DemolitionSeconds),
                ConstructionProjectKind.Demolish when repairPoints == 0 => new BuildSpecification(new[] {
                    new ConstructionStage("clear-ruins", durability.DemolitionSeconds, Array.Empty<ConstructionMaterial>()) }),
                _ => throw new ArgumentException("Invalid facility work kind or repair amount.")
            };
        }
        public bool TryBegin(string id, ConstructionProjectKind kind, double savedRepairPoints, out FacilityWorkReservation work, out string reason, bool restoring = false)
        {
            work = default;
            if (!restoring && kind == ConstructionProjectKind.Demolish && !facilities.AllowsRemoval(id, out reason)) return false;
            if (!double.IsFinite(savedRepairPoints) || savedRepairPoints < 0 || kind != ConstructionProjectKind.Repair && savedRepairPoints != 0)
            { reason = "수리량이 올바르지 않습니다."; return false; }
            if (!facilities.TryGet(id, out var node) || node.Definition.Durability == null)
            { reason = "내구와 복구 정의가 있는 시설이 필요합니다."; return false; }
            if (active.ContainsKey(id)) { reason = "이 시설은 이미 복구 작업을 예약했습니다."; return false; }
            if (!restoring && facilities.IsBurning(id)) { reason = "불을 끈 뒤 복구 작업을 요청하세요."; return false; }
            if (!restoring && kind == ConstructionProjectKind.Demolish && !facilities.CanRecoverRuin(node))
            { reason = "잔해의 유체·개별 물품·예약을 먼저 정리하세요."; return false; }
            if (kind == ConstructionProjectKind.Demolish && (occupied == null || !restoring && occupied(id)))
            { reason = occupied == null ? "잔해 사용 여부 조회가 연결되지 않았습니다." : "사용자·수감자·출하 예약을 먼저 정리하세요."; return false; }
            if (kind == ConstructionProjectKind.Repair ? node.Ruined || node.Durability >= node.Definition.Durability.Capacity :
                (kind != ConstructionProjectKind.Rebuild && kind != ConstructionProjectKind.Demolish) || !node.Ruined)
            { reason = "수리는 손상된 시설에, 재건과 철거는 파괴된 잔해에 요청할 수 있습니다."; return false; }
            double points = kind == ConstructionProjectKind.Repair ?
                (savedRepairPoints > 0 ? savedRepairPoints : node.Definition.Durability.Capacity - node.Durability) : 0;
            var specification = RecreateSpecification(node.Definition, kind, points);
            work = new FacilityWorkReservation(this, node, ++serial, kind, points, specification);
            active.Add(id, work); facilities.OperationChanged(); reason = null; return true;
        }
        internal bool IsCurrent(in FacilityWorkReservation work) => active.TryGetValue(work.Id, out var found) && found.Serial == work.Serial &&
            facilities.TryGet(work.Id, out var node) && ReferenceEquals(node, work.Node) &&
            (work.Kind == ConstructionProjectKind.Repair ? !node.Ruined : node.Ruined);
        internal bool CanProgress(in FacilityWorkReservation work) => IsCurrent(work) && !facilities.IsBurning(work.Id) &&
            (work.Kind != ConstructionProjectKind.Demolish || facilities.AllowsRemoval(work.Id, out _)) &&
            (work.Kind != ConstructionProjectKind.Demolish || facilities.CanRecoverRuin(work.Node)) &&
            (work.Kind != ConstructionProjectKind.Demolish || occupied != null && !occupied(work.Id)) &&
            (work.Kind != ConstructionProjectKind.Rebuild || facilities.CanRecommission(work.Node));
        internal void Release(in FacilityWorkReservation work)
        {
            if (!active.TryGetValue(work.Id, out var found) || found.Serial != work.Serial)
                throw new InvalidOperationException("Facility work reservation already released: " + work.Id);
            active.Remove(work.Id); facilities.OperationChanged();
        }
        internal bool TryFinish(in FacilityWorkReservation work, Func<CellCoord, string, int, StockReservation, bool> recover, out string reason)
        {
            if (!CanProgress(work)) { reason = "시설 상태·화재·재고 예약을 정리한 뒤 작업을 재개합니다."; return false; }
            var node = work.Node;
            if (work.Kind == ConstructionProjectKind.Repair)
            {
                if (!node.Repair(work.RepairPoints)) { reason = "수리할 내구가 없습니다."; return false; }
            }
            else if (work.Kind == ConstructionProjectKind.Rebuild)
            {
                if (!node.Reconstruct()) { reason = "재건할 잔해가 없습니다."; return false; }
                facilities.Recommission(node);
            }
            else
            {
                if (!node.RecoverRuinStock(recover) || !facilities.RemoveEmptyRuin(node.Id))
                { reason = "잔해의 물품·유체·예약·사용자를 먼저 정리해야 합니다."; return false; }
            }
            Release(work); Changed(node); reason = null; return true;
        }
    }
}
