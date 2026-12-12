using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public readonly struct ParticipantHealth
    {
        public bool Down { get; }
        public bool Wounded { get; }
        public long InjuryRevision { get; }
        public CellCoord Cell { get; }
        internal ParticipantHealth(WorldActor actor) { Down = actor.IsDowned; Wounded = actor.Wounded; InjuryRevision = actor.InjuryRevision; Cell = actor.Cell; }
    }
    public sealed partial class ActorPopulation
    {
        // Off-site actors have no home cell and are excluded from local occupancy, gas and rescue queries.
        private readonly Dictionary<string, WorldActor> remote = new(StringComparer.Ordinal);
        public IEnumerable<WorldActor> RemoteMembers => remote.Values;
        public bool TryFindRemote(string id, out WorldActor actor)
        {
            actor = null;
            return id != null && (remote.TryGetValue(id, out actor) || away.TryGetValue(id,out actor) && actor.CapturedAway);
        }
        internal bool TryFindParticipant(string id, out WorldActor actor) =>
            TryFind(id, out actor) || TryFindRemote(id, out actor) ||
            id != null && away.TryGetValue(id, out actor) && actor.OnExpedition;
        internal bool TryFindIdentity(string id, out WorldActor actor) =>
            TryFind(id, out actor) || TryFindRemote(id, out actor) || id != null && away.TryGetValue(id, out actor);

        public bool TryReadParticipantHealth(string id, out ParticipantHealth health)
        {
            health = default;
            if (!TryFindParticipant(id, out var actor)) return false;
            health = new ParticipantHealth(actor); return true;
        }

        public bool TryRegisterRemote(string id, SavedBody saved = null, int version = int.MaxValue, CharacterOriginProfile origin = null)
        {
            WorldActor actor;
            if (!(saved == null ? TrySpawn(id, default, null, out actor, origin) :
                TryRestore(id, default, saved, version, out actor))) return false;
            MoveOffSite(actor);
            return true;
        }
        private void MoveOffSite(WorldActor actor)
        {
            RemoveLocalActor(actor.Id);
            remote.Add(actor.Id, actor);
        }

        public bool TryHitRemote(string id, uint seed, double fraction) =>
            TryFindRemote(id, out var actor) && Bodies.TryApplyParticipantHit(actor.Body, seed, fraction, out _);

        // 여행 조회에는 포획 주민도 포함되지만 방문객으로 옮길 때는 출발 명부와 신분이 모두 맞아야 한다.
        private static bool TryFindVisitor(Dictionary<string, WorldActor> roster, string id, out WorldActor actor)
        {
            actor = null;
            return id != null && roster.TryGetValue(id, out actor) &&
                !actor.IsVisiting && !actor.OnExpedition && !actor.CapturedAway;
        }

        public bool TryReceiveRemoteVisit(string id, Func<CellCoord> location)
        {
            if (location == null || !TryFindVisitor(remote, id, out var actor) || !remote.Remove(id)) return false;
            AddLocalActor(id, actor); actor.BeginVisit(location);
            Bodies.TrackRecovery(actor.Body); return true;
        }

        public bool TryResumeAbsentJourney(string id)
        {
            if (!TryFindVisitor(away, id, out var actor)) return false;
            away.Remove(id); remote.Add(id, actor); Bodies.TrackRecovery(actor.Body); return true;
        }
        public bool TryRetainRemoteVisitor(string id)
        {
            if (!TryFindVisitor(remote, id, out var actor) || !remote.Remove(id)) return false;
            away.Add(id, actor); Bodies.UntrackRecovery(actor.Body); return true;
        }
        public bool CanSendResidentCaptive(string id) => TryFind(id,out var actor) && !actor.IsVisiting && !actor.OnExpedition && !actor.CapturedAway;
        public bool TrySendResidentCaptive(string id)
        {
            if(!CanSendResidentCaptive(id))return false;
            var actor=actors[id];
            RemoveLocalActor(id);actor.CapturedAway=true;away.Add(id,actor);
            Bodies.TrackRecovery(actor.Body);return true;
        }
        public bool TrySendVisitOnJourney(string id)
        {
            if (!TryFind(id, out var actor) || !actor.IsVisiting || actor.OnExpedition || actor.CapturedAway) return false;
            actor.LeaveVisit(); RemoveLocalActor(id); remote.Add(id, actor); return true;
        }

        public bool TryEndRemoteVisit(string id)
        {
            if (!TryFindVisitor(remote, id, out var actor) || !remote.Remove(id)) return false;
            Bodies.UntrackRecovery(actor.Body); return true;
        }

        public bool TryApplyOffsiteCombatHit(string id, uint seed, double fraction, out BodyPartSnapshot hit)
        {
            hit = default;
            return TryFindRemote(id, out var actor) ? Bodies.TryApplyParticipantHit(actor.Body, seed, fraction, out hit) :
                TryApplyExpeditionHit(id, seed, fraction, out hit);
        }

        public void RestoreRemoteStrength(string id, double ratio)
        {
            if (!(ratio >= 0 && ratio <= 1) || !TryFindRemote(id, out var actor) || actor.Body == null)
                throw new ArgumentException("Invalid legacy guard: " + id);
            actor.Body.CapHealth(ratio);
        }

        public bool TryReceivePrisoner(string id, string returningWith, Func<CellCoord, bool> admit)
        {
            if (admit == null || returningWith == null || !away.TryGetValue(returningWith, out var escort) || !escort.OnExpedition ||
                !TryFindVisitor(remote, id, out var actor) || !remote.Remove(id)) return false;
            var arrival = escort.Cell;
            AddLocalActor(id, actor);
            actor.BeginVisit(() => arrival);
            if (!admit(arrival))
            {
                actor.LeaveVisit(keepVisitCell: false);
                MoveOffSite(actor);
                return false;
            }
            if (!actor.IsVisiting) throw new InvalidOperationException("Returning prisoner lost its visiting role: " + id);
            Bodies.TrackRecovery(actor.Body);
            return true;
        }

        public bool TryBindNeedExposure(string id, Func<string,int> slot, Func<int,double> deficit, out Action<double> advance)
        {
            advance = null;
            if (!TryFindParticipant(id, out var actor)) return false;
            advance = actor.BindNeedExposure(slot, deficit);
            return true;
        }
    }
}
