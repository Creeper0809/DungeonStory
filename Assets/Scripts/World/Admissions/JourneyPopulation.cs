using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using DungeonStory.World.Construction;

namespace DungeonStory.World.Runtime
{
    // Creates the same off-site bodies/profiles for every non-resident travelling group.
    // Mission owners choose identities and contents; Travel owns the resulting membership.
    public sealed partial class JourneyPopulation
    {
        private readonly ActorPopulation actors;
        private readonly ResidentSimulation residents;
        private readonly TravelParties travel;
        private readonly Predicate<string> deployed;
        private readonly Predicate<string> canEndPossessions;
        private readonly Action<string> endPossessions;
        private readonly Func<string, CharacterOriginProfile> originForSpecies;
        private readonly List<TravelPartyView> parties = new();
        public JourneyPopulation(ActorPopulation actors, ResidentSimulation residents, TravelParties travel, Predicate<string> deployed,
            Predicate<string> canEndPossessions, Action<string> endPossessions, Func<string, CharacterOriginProfile> originForSpecies = null)
        {
            this.actors = actors ?? throw new ArgumentNullException(nameof(actors));
            this.residents = residents ?? throw new ArgumentNullException(nameof(residents));
            this.travel = travel ?? throw new ArgumentNullException(nameof(travel));
            this.deployed = deployed ?? throw new ArgumentNullException(nameof(deployed));
            this.canEndPossessions = canEndPossessions ?? throw new ArgumentNullException(nameof(canEndPossessions));
            this.endPossessions = endPossessions ?? throw new ArgumentNullException(nameof(endPossessions));
            this.originForSpecies = originForSpecies;
        }
        public bool TryDepart(string definition, string identity, int count, CharacterAllegiance allegiance,
            IReadOnlyList<string> equipment, HexCoord from, HexCoord destination, out string partyId, out string reason,
            BuilderQualifications training = null, string objective = null, string target = null, string species = null)
        {
            partyId = null;
            if (string.IsNullOrWhiteSpace(identity) || count < 1 || allegiance == CharacterAllegiance.Ally ||
                !Enum.IsDefined(typeof(CharacterAllegiance), allegiance) || equipment == null)
            { reason = "방문 부대의 인원·신분·장비 정의가 필요합니다."; return false; }
            var members = new string[count];
            for (int i = 0; i < members.Length; i++)
            {
                members[i] = identity + ":" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (actors.HasIdentity(members[i])) { reason = "이미 존재하는 여행 인물입니다: " + members[i]; return false; }
            }
            var created = new List<string>();
            try
            {
                foreach (var id in members)
                {
                    if (!actors.TryRegisterRemote(id, origin: originForSpecies?.Invoke(species)))
                        throw new InvalidOperationException("Cannot prepare travelling actor: " + id);
                    created.Add(id); residents.RegisterVisitor(id, allegiance);
                    if (equipment.Count > 0 && !actors.ReceiveEquipment(id, equipment))
                        throw new ArgumentException("Unregistered travel equipment for " + id);
                }
                if (travel.TryStart(definition, members, from, destination, out partyId, out reason))
                { origins.Add(partyId, new JourneyBackground(training ?? BuilderQualifications.None, objective, target)); return true; }
            }
            catch
            {
                RollBack(created); throw;
            }
            RollBack(created); return false;
        }
        private void RollBack(List<string> created)
        {
            foreach (var id in created)
            {
                endPossessions(id);
                if (residents.Residents.TryReadAllegiance(id, out _) && !residents.EndVisit(id))
                    throw new InvalidOperationException("Cannot release prepared travel profile: " + id);
                if (!actors.TryEndRemoteVisit(id)) throw new InvalidOperationException("Cannot release prepared travel body: " + id);
            }
        }
        internal bool TryDepartRaidRoster(string definition,string identity,IReadOnlyList<DungeonStory.World.Industry.RaidTroopRequest> roster,
            HexCoord from,HexCoord destination,string objective,string target,out string party,out DungeonStory.World.Industry.RaidMemberAssignment[] assignments,out string reason)
        {
            party=null;assignments=null;reason=null;
            var created=new List<string>();var mapped=new List<DungeonStory.World.Industry.RaidMemberAssignment>();
            int serial=0;
            foreach(var request in roster)for(int i=0;i<request.Entry.Count;i++)
            { string id=identity+":"+(serial++).ToString(System.Globalization.CultureInfo.InvariantCulture);if(actors.HasIdentity(id)){reason="Existing raid identity: "+id;return false;}mapped.Add(new(id,request.Entry.InvaderKind)); }
            try
            {
                int index=0;
                foreach(var request in roster)for(int i=0;i<request.Entry.Count;i++)
                {
                    string id=mapped[index++].Character;
                    if(!actors.TryRegisterRemote(id,origin:originForSpecies?.Invoke(request.Species)))throw new InvalidOperationException("Cannot prepare raid actor: "+id);
                    created.Add(id);residents.RegisterVisitor(id,CharacterAllegiance.Hostile);
                    if(request.Equipment.Count>0 && !actors.ReceiveEquipment(id,request.Equipment))throw new ArgumentException("Unregistered raid equipment: "+id);
                }
                if(travel.TryStart(definition,created,from,destination,out party,out reason))
                { origins.Add(party,new JourneyBackground(BuilderQualifications.None,objective,target));assignments=mapped.ToArray();return true; }
            }
            catch { RollBack(created);throw; }
            RollBack(created);return false;
        }
        internal bool MatchesRaidTroop(string id,DungeonStory.World.Industry.RaidTroopRequest request,out string reason)
        {
            if(!actors.TryFindRemote(id,out var actor)){reason="Missing garrison actor: "+id;return false;}
            if(request.Species!=null && (!actors.Appearance.TryRead(id,out var appearance) || appearance.Species!=request.Species))
            {reason="Garrison species does not match roster: "+id;return false;}
            var required=new Dictionary<string,int>(StringComparer.Ordinal);
            foreach(var item in request.Equipment){required.TryGetValue(item,out int count);required[item]=count+1;}
            foreach(var item in actor.EquippedItems)if(required.TryGetValue(item,out int count))required[item]=count-1;
            foreach(var pair in required)if(pair.Value>0){reason="Garrison lacks roster equipment: "+id+" / "+pair.Key;return false;}
            // Construction qualifications are not an Actor proficiency. Existing guards
            // have no qualification query, so do not manufacture those capabilities.
            if(request.Training.Ids.Count>0){reason="Garrison construction qualification verification is unavailable: "+id;return false;}
            reason=null;return true;
        }
        public bool TryDepartExisting(string definition, IReadOnlyList<string> members, HexCoord from, HexCoord destination, out string party, out string reason, string objective = null, string target = null)
        {
            party = null;
            foreach (string id in members)
                if (!actors.TryFindRemote(id, out _) || !residents.Residents.TryReadAllegiance(id, out var side) || side == CharacterAllegiance.Ally || deployed(id))
                { reason = "여행할 방문 인물이 준비되지 않았습니다: " + id; return false; }
            if (!travel.TryStart(definition, members, from, destination, out party, out reason)) return false;
            origins.Add(party, new JourneyBackground(BuilderQualifications.None, objective, target)); return true;
        }
        public void CompleteTransferredParty(string party)
        {
            if (travel.TryRead(party, out _)) throw new InvalidOperationException("Travel still owns the transferred party: " + party);
            if (!origins.Remove(party)) throw new InvalidOperationException("Missing transferred party background: " + party);
        }
        public void AdvanceNeeds(double seconds)
        {
            parties.Clear(); travel.CollectParties(parties);
            foreach (var party in parties)
                foreach (var id in party.Members)
                    if (!deployed(id) && actors.TryFindRemote(id, out var actor))
                        residents.AdvanceVisitingNeeds(actor.Id, seconds, false);
        }
        public void BindRestored()
        {
            parties.Clear(); travel.CollectParties(parties);
            foreach (var party in parties)
                foreach (var id in party.Members)
                {
                    if (!actors.TryFindRemote(id, out var participant))
                    {
                        if (!actors.TryReadExpeditionWalking(id, out _)) throw new ArgumentException("Missing saved travel character: " + id);
                        continue;
                    }
                    if(participant.CapturedAway)
                    {
                        if(!residents.IsCapturedResidentAway(id))throw new ArgumentException("Captured resident has no routine owner: "+id);
                        continue;
                    }
                    if (!residents.Residents.TryReadAllegiance(id, out var allegiance) || !residents.BindSavedVisit(id, allegiance))
                        throw new ArgumentException("Travel character role is missing or already owned: " + id);
                }
        }
        public bool Contains(string id)
        {
            parties.Clear(); travel.CollectParties(parties);
            foreach (var party in parties) foreach (var member in party.Members) if (member == id) return true;
            return false;
        }
        public bool TryEndJourney(string partyId, out string reason)
        {
            if (!travel.TryRead(partyId, out var party)) { reason = "종료할 여행 부대가 없습니다."; return false; }
            foreach (var id in party.Members)
                if (deployed(id) || !actors.TryFindRemote(id, out _) || !residents.Residents.TryReadAllegiance(id, out var side) || side == CharacterAllegiance.Ally || !canEndPossessions(id))
                { reason = "전장에 남았거나 귀환 처리가 필요한 인물입니다: " + id; return false; }
            if (!travel.TryFinish(partyId, out reason)) return false;
            origins.Remove(partyId);
            foreach (var id in party.Members)
            {
                endPossessions(id);
                if (!residents.EndVisit(id) || !actors.TryEndRemoteVisit(id)) throw new InvalidOperationException("Cannot end remote journey: " + id);
            }
            return true;
        }
    }
}
