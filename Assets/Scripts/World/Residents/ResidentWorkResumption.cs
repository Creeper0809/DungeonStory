using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    [Serializable] public sealed class SavedResidentWorkToken
    {
        public string kind, station, work;
    }

    // A resident's return intentions, never another copy of a provider's work or reservations.
    internal sealed class ResidentWorkResumption
    {
        private readonly List<ResidentStationWorkToken> pending = new();
        private ResidentStationWorkToken? active;

        internal void Observe(IResidentStationWork work, string resident)
        {
            if (work is not IResidentResumableStationWork source) return;
            if (source.TryCaptureWork(resident, out var token))
            {
                if (active.HasValue && !active.Value.Equals(token)) Remember(source, resident, active.Value);
                active = token;
                pending.Remove(token);
            }
            else if (active.HasValue && !source.HasWork(resident, active.Value)) active = null;
        }

        internal void Suspend(IResidentStationWork work, string resident)
        {
            if (active.HasValue && work is IResidentResumableStationWork source) Remember(source, resident, active.Value);
            active = null;
        }

        private void Remember(IResidentResumableStationWork source, string resident, ResidentStationWorkToken token)
        {
            if (source.HasWork(resident, token) && !pending.Contains(token)) pending.Add(token);
        }

        private static bool Matches(ResidentStationWorkToken token, string kind, string station) =>
            token.Kind == kind && (station == null || token.Station == station);

        internal bool TryResume(IResidentStationWork work, string resident, string kind, string station, Func<string, bool> canReach)
        {
            if (work is not IResidentResumableStationWork source) return false;
            Prune(source, resident);
            for (int i = 0; i < pending.Count; i++)
            {
                var token = pending[i];
                if (Matches(token, kind, station) && TryClaim(source, resident, token, canReach)) return true;
            }
            return false;
        }
        internal bool TryResumeExact(IResidentStationWork work, string resident, ResidentStationWorkToken token, Func<string, bool> canReach) =>
            work is IResidentResumableStationWork source && source.HasWork(resident, token) && TryClaim(source, resident, token, canReach);
        private bool TryClaim(IResidentResumableStationWork source, string resident, ResidentStationWorkToken token, Func<string, bool> canReach)
        {
            if (!source.TryResumeWork(resident, token, canReach)) return false;
            pending.Remove(token); active = token;
            return true;
        }

        private void Prune(IResidentResumableStationWork source, string resident)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
                if (!source.HasWork(resident, pending[i])) pending.RemoveAt(i);
        }

        internal SavedResidentWorkToken[] Capture(IResidentStationWork work, string resident)
        {
            if (work is IResidentResumableStationWork source) Prune(source, resident);
            var rows = new List<SavedResidentWorkToken>(pending.Count + 1);
            foreach (var token in pending) Add(token);
            // Also preserve an assignment lost between provider handover and the next resident tick.
            if (active.HasValue && work is IResidentResumableStationWork owner && owner.HasWork(resident, active.Value) && !pending.Contains(active.Value)) Add(active.Value);
            return rows.ToArray();
            void Add(ResidentStationWorkToken token) => rows.Add(new SavedResidentWorkToken { kind = token.Kind, station = token.Station, work = token.Work });
        }

        internal void Restore(SavedResidentWorkToken[] rows, Func<string, bool> knownKind)
        {
            if (rows == null) return;
            foreach (var row in rows)
            {
                if (row == null || !knownKind(row.kind)) throw new ArgumentException("Unknown resumed work kind.");
                var token = new ResidentStationWorkToken(row.kind, row.station, row.work);
                if (pending.Contains(token)) throw new ArgumentException("Duplicate resumed work identity.");
                pending.Add(token);
            }
        }
    }
}
