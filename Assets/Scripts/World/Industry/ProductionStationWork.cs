using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed class ProductionStationWork : IResidentStationWork, IResidentStationCandidates, IResidentResumableStationWork
    {
        private readonly FacilitySystem facilities;
        public bool TryCaptureWork(string resident, out ResidentStationWorkToken token)
        {
            var node = AssignedStation(resident);
            string work = node?.CaptureProductionWork(resident);
            token = work == null ? default : new ResidentStationWorkToken(ResidentWorkKinds.Production, node.Id, work);
            return work != null;
        }
        public bool TryReadCurrentRecipe(string resident, out string formula, out string product)
        {
            formula = product = null;
            var node = AssignedStation(resident);
            return node != null && node.TryReadCurrentProductionRecipe(resident, out formula, out product);
        }
        public bool HasWork(string resident, in ResidentStationWorkToken token) =>
            token.Kind == ResidentWorkKinds.Production && token.Station != null && facilities.TryGet(token.Station, out var node) && node.HasProductionWork(resident, token.Work);
        public bool TryResumeWork(string resident, in ResidentStationWorkToken token, Func<string, bool> canReach) =>
            HasWork(resident, token) && AssignedStation(resident) == null && facilities.TryGet(token.Station, out var node) &&
            canReach != null && canReach(node.Id) && node.ResumeProductionWork(resident, token.Work);
        private readonly IReadOnlyList<(string kind, StationDutyOptions options)> duties;
        internal ProductionStationWork(FacilitySystem facilities)
        {
            this.facilities = facilities;
            var production = new StationDutyOptions(true, true, "Producing", null, preparationDuty: PreparationDuty);
            duties = Array.AsReadOnly(new[] { (ResidentWorkKinds.Production, production) });
        }

        private string PreparationDuty(string resident, string station) =>
            station != null && facilities.TryGet(station, out var node) && node.IsPreparingFood(resident)
                ? ResidentWorkKinds.Cooking : null;

        IReadOnlyList<(string kind, StationDutyOptions options)> IResidentStationWork.Duties => duties;

        bool IResidentStationWork.HasStationWork
        {
            get
            {
                var processors = facilities.StaffedProcessors;
                for (int i = 0; i < processors.Count; i++)
                    if (processors[i].OffersProductionClaim) return true;
                return false;
            }
        }

        private FacilityNode AssignedStation(string resident)
        {
            if (resident == null) return null;
            var processors = facilities.StaffedProcessors;
            for (int i = 0; i < processors.Count; i++)
                if (processors[i].HoldsProductionWorker(resident)) return processors[i];
            return null;
        }

        public bool HoldsAssignment(string resident, string station) => station == null
            ? AssignedStation(resident) != null
            : resident != null && facilities.TryGet(station, out var node) && node.HoldsProductionWorker(resident);

        bool IResidentStationWork.TryGetCommittedWorkKind(string resident, out string kind)
        {
            kind = AssignedStation(resident) != null ? ResidentWorkKinds.Production : null;
            return kind != null;
        }

        // Directed-work previews assume the caller releases this resident's old assignment before claiming.
        private bool CanClaim(string resident, string kind, FacilityNode node, Func<string, bool> canReach, bool afterRelease = false)
        {
            if (kind != ResidentWorkKinds.Production || string.IsNullOrWhiteSpace(resident) || canReach == null ||
                node == null || !node.OffersProductionWork ||
                !node.CanAssignProductionWorker(resident)) return false;
            var assigned = AssignedStation(resident);
            return (afterRelease || assigned == null || assigned == node) && canReach(node.Id);
        }

        private bool TryClaim(string resident, string kind, FacilityNode node, Func<string, bool> canReach) =>
            CanClaim(resident, kind, node, canReach) &&
            (node.HoldsProductionWorker(resident) || node.TryAssignProductionWorker(resident));

        public bool TryReadCandidateStations(string resident, string kind, List<string> stations)
        {
            if(stations==null)throw new ArgumentNullException(nameof(stations));
            stations.Clear();
            if(kind!=ResidentWorkKinds.Production)return false;
            if(string.IsNullOrWhiteSpace(resident))return true;
            var assigned=AssignedStation(resident);
            if(assigned!=null){stations.Add(assigned.Id);return true;}
            foreach(var node in facilities.StaffedProcessors)
                if(node.OffersProductionWork && node.CanAssignProductionWorker(resident))stations.Add(node.Id);
            return true;
        }

        bool IResidentTargetedStationWork.CanClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach) =>
            station != null && facilities.TryGet(station, out var node) && CanClaim(resident, kind, node, canReach, afterRelease: true);

        bool IResidentTargetedStationWork.TryClaimSpecifiedStation(string resident, string kind, string station, Func<string, bool> canReach) =>
            station != null && facilities.TryGet(station, out var node) && TryClaim(resident, kind, node, canReach);

        bool IResidentStationWork.TryClaimStation(string resident, string kind, Func<string, bool> canReach)
        {
            if (kind != ResidentWorkKinds.Production || string.IsNullOrWhiteSpace(resident) || canReach == null) return false;
            var claimed = AssignedStation(resident);
            if (claimed != null) return TryClaim(resident, kind, claimed, canReach);
            var processors = facilities.StaffedProcessors;
            for (int i = 0; i < processors.Count; i++)
                if (TryClaim(resident, kind, processors[i], canReach)) return true;
            return false;
        }

        bool IResidentStationWork.TryGetAssignedStation(string resident, out string station)
        {
            var claimed = AssignedStation(resident);
            station = claimed != null && claimed.OffersProductionWork ? claimed.Id : null;
            return station != null;
        }

        void IResidentStationWork.ReleaseStationClaim(string resident) => AssignedStation(resident)?.ReleaseProductionWorker(resident);

        void IResidentStationWork.ReportPresence(string resident, string station, CellCoord? stand)
        {
            if (facilities.TryGet(station, out var node) && node.HoldsProductionWorker(resident))
                node.SetProductionPresence(resident, stand);
        }

        void IResidentStationWork.ReportUnreachable(string resident, string station)
        {
            if (facilities.TryGet(station, out var node) && node.HoldsProductionWorker(resident))
                node.ReleaseProductionWorker(resident);
        }

        public void ValidateAssignments(SavedResident[] residents, Func<string, bool> hasOtherAssignment)
        {
            SavedResident.ValidateStationAssignments(AssignedWorkers(), residents, ResidentWorkKinds.Production, hasOtherAssignment);
            var known=new HashSet<string>(StringComparer.Ordinal);
            if(residents!=null)foreach(var row in residents)known.Add(row.id);
            foreach(var node in facilities.StaffedProcessors)
                foreach(var order in node.ReadProductionQueue())
                    if(order.AssignedWorker!=null && !known.Contains(order.AssignedWorker))
                        throw new ArgumentException("Unknown production order worker: "+order.AssignedWorker);
        }

        private IEnumerable<string> AssignedWorkers()
        {
            foreach (var processor in facilities.StaffedProcessors)
                {
                    if (processor.ProductionWorker != null) yield return processor.ProductionWorker;
                    if (processor.IncomingProductionWorker != null) yield return processor.IncomingProductionWorker;
                }
        }
    }
}
