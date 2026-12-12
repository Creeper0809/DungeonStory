using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed class WorldStationWork : IResidentStationWork, IResidentStationCandidates, IResidentStationCargo, IResidentResumableStationWork
    {
        public readonly struct Provider
        {
            internal readonly IResidentStationWork Work;
            internal readonly Func<string, string, bool> HoldsAssignment;
            public Provider(IResidentStationWork work, Func<string, string, bool> holdsAssignment)
            {
                Work = work ?? throw new ArgumentNullException(nameof(work));
                HoldsAssignment = holdsAssignment ?? throw new ArgumentNullException(nameof(holdsAssignment));
            }
        }

        private readonly Provider[] providers;
        private readonly Dictionary<string, IResidentStationWork> byKind = new(StringComparer.Ordinal);

        private readonly IReadOnlyList<(string kind, StationDutyOptions options)> duties;
        IReadOnlyList<(string kind, StationDutyOptions options)> IResidentStationWork.Duties => duties;

        public WorldStationWork(params Provider[] providers)
        {
            this.providers = (Provider[])providers.Clone();
            var duties = new List<(string kind, StationDutyOptions options)>();
            foreach (var provider in this.providers)
                foreach (var duty in provider.Work.Duties)
                {
                    byKind.Add(duty.kind, provider.Work);
                    duties.Add(duty);
                }
            this.duties = duties.AsReadOnly();
        }

        public bool HasOtherAssignment(IResidentStationWork requester, string resident)
        {
            foreach (var provider in providers)
                if (provider.Work != requester && provider.HoldsAssignment(resident, null)) return true;
            return false;
        }

        public bool HasStationWork
        {
            get
            {
                foreach (var provider in providers)
                    if (provider.Work.HasStationWork) return true;
                return false;
            }
        }

        public bool TryClaimStation(string resident, string kind, Func<string, bool> canReach) =>
            kind != null && byKind.TryGetValue(kind, out var work) && !HasOtherAssignment(work, resident) &&
            work.TryClaimStation(resident, kind, canReach);

        public bool TryReadCandidateStations(string resident, string kind, List<string> stations)
        {
            if (stations == null) throw new ArgumentNullException(nameof(stations));
            stations.Clear();
            if (kind == null || !byKind.TryGetValue(kind, out var work) || work is not IResidentStationCandidates source)
                return false;
            if (HasOtherAssignment(work, resident)) return true;
            return source.TryReadCandidateStations(resident, kind, stations);
        }

        public bool AcceptsHeldCargo(string resident, string kind) =>
            kind != null && byKind.TryGetValue(kind, out var work) &&
            work is IResidentStationCargo cargo && cargo.AcceptsHeldCargo(resident, kind);

        public bool TryCaptureWork(string resident, out ResidentStationWorkToken token)
        {
            if (AssignmentOwner(resident, null) is IResidentResumableStationWork source)
                return source.TryCaptureWork(resident, out token);
            token = default; return false;
        }
        public bool HasWork(string resident, in ResidentStationWorkToken token) =>
            token.Kind != null && byKind.TryGetValue(token.Kind, out var work) &&
            work is IResidentResumableStationWork source && source.HasWork(resident, token);
        public bool TryResumeWork(string resident, in ResidentStationWorkToken token, Func<string, bool> canReach) =>
            token.Kind != null && byKind.TryGetValue(token.Kind, out var work) && !HasOtherAssignment(work, resident) &&
            work is IResidentResumableStationWork source && source.TryResumeWork(resident, token, canReach);

        public bool CanClaimSpecifiedStation(string resident,string kind,string station,Func<string,bool> canReach) =>
            kind != null && byKind.TryGetValue(kind,out var work) &&
            work is IResidentTargetedStationWork target && target.CanClaimSpecifiedStation(resident,kind,station,canReach);
        public bool TryClaimSpecifiedStation(string resident,string kind,string station,Func<string,bool> canReach) =>
            kind != null && byKind.TryGetValue(kind,out var work) && !HasOtherAssignment(work,resident) &&
            work is IResidentTargetedStationWork target && target.TryClaimSpecifiedStation(resident,kind,station,canReach);

        public bool TryGetCommittedWorkKind(string resident, out string kind)
        {
            foreach (var provider in providers)
                if (provider.Work.TryGetCommittedWorkKind(resident, out kind)) return true;
            kind = null;
            return false;
        }

        public bool TryGetAssignedStation(string resident, out string station)
        {
            foreach (var provider in providers)
                if (provider.Work.TryGetAssignedStation(resident, out station)) return true;
            station = null;
            return false;
        }

        private IResidentStationWork AssignmentOwner(string resident, string station)
        {
            foreach (var provider in providers)
                if (provider.HoldsAssignment(resident, station)) return provider.Work;
            return null;
        }

        public void ReleaseStationClaim(string resident) =>
            AssignmentOwner(resident, null)?.ReleaseStationClaim(resident);

        public void ReportPresence(string resident, string station, CellCoord? stand) =>
            AssignmentOwner(resident, station)?.ReportPresence(resident, station, stand);

        public void ReportUnreachable(string resident, string station) =>
            AssignmentOwner(resident, station)?.ReportUnreachable(resident, station);
    }
}
