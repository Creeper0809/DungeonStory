using System;
using System.Collections.Generic;

namespace DungeonStory.World.Travel
{
    public readonly struct TravelCapture
    {
        public string Winner { get; }
        public string Loser { get; }
        public string Site { get; }
        public TravelCapture(string winner, string loser, string site)
        {
            TravelValidation.Text(winner, nameof(winner)); TravelValidation.Text(loser, nameof(loser)); TravelValidation.Text(site, nameof(site));
            if (winner == loser) throw new ArgumentException("A group cannot capture itself.");
            Winner = winner; Loser = loser; Site = site;
        }
    }
    public sealed partial class TravelParties
    {
        private readonly Dictionary<string, HashSet<string>> followers = new(StringComparer.Ordinal);
        // Prepared local-role admission runs only after both real journeys and memberships are validated.
        public bool TryStartCapturedReturn(string carrierDefinition,string captiveDefinition,string carrier,string captive,
            DungeonStory.World.WorldMap.HexCoord from,DungeonStory.World.WorldMap.HexCoord destination,string captureSite,
            Func<bool> accept,out string carrierParty,out string captiveParty,out string reason)
        {
            carrierParty=captiveParty=null;
            if(advancing||notifying||accept==null||world==null||string.IsNullOrWhiteSpace(carrier)||string.IsNullOrWhiteSpace(captive)||carrier==captive||
                membership.ContainsKey(carrier)||membership.ContainsKey(captive)||nextParty>long.MaxValue-2||string.IsNullOrWhiteSpace(captureSite)||
                !definitions.TryGetValue(carrierDefinition??"",out var carrierKind)||!definitions.TryGetValue(captiveDefinition??"",out var captiveKind)||
                carrierKind.Faction==captiveKind.Faction||captiveKind.PlayerControlled||!carrierKind.Profile.CanAssist)
                return Reject("Existing carrier, captive identities and registered opposing travel definitions are required.",out reason);
            if(!HexJourney.TryCreate(world,from,destination,out var journey)||
                !HexJourney.TryCreate(world,from,destination,out var captiveJourney))
                return Reject("The real return destination is unreachable.",out reason);
            string first="party:"+(nextParty+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string second="party:"+(nextParty+2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var winner=new TravelParty(first,carrierKind,new[]{carrier},journey,from);
            var prisoner=new TravelParty(second,captiveKind,new[]{captive},captiveJourney,from){Captured=true};
            bool accepted;notifying=true;
            try{accepted=accept();}finally{notifying=false;}
            if(!accepted)return Reject("Local capture ownership rejected the departure.",out reason);
            nextParty+=2;parties.Add(first,winner);parties.Add(second,prisoner);
            membership.Add(carrier,first);membership.Add(captive,second);AddCell(from,first);Attach(prisoner,winner,captureSite);
            carrierParty=first;captiveParty=second;Revision++;reason=null;return true;
        }
        public bool TryDetainAtSite(TravelHold hold, string partyId, string site, string captorFaction, out string reason)
        {
            if (advancing || notifying || !HoldsParty(hold, partyId) ||
                !parties.TryGetValue(partyId ?? "", out var loser) || loser.Hold != hold ||
                loser.Captured || loser.Following != null || loser.CaptureSite != null || !loser.Journey.Arrived ||
                world == null || !world.TryGetSite(site ?? "", out var location) || location.Cell != loser.Journey.Cell)
                return Reject("해당 거점에 도착해 단독 점유 중인 부대만 억류할 수 있습니다.", out reason);
            if (!HasFaction(captorFaction) || captorFaction == loser.Definition.Faction)
                return Reject("등록된 다른 진영만 부대를 억류할 수 있습니다.", out reason);

            var prepared = new List<(TravelParty Group, HexJourney Journey)>();
            bool Prepare(TravelParty group)
            {
                if (!HexJourney.TryCreate(world, location.Cell, location.Cell, out var journey)) return false;
                prepared.Add((group, journey)); return true;
            }
            if (!Prepare(loser)) return Reject("거점의 실제 억류 위치를 구성할 수 없습니다.", out reason);
            if (followers.TryGetValue(loser.Id, out var related))
                foreach (var id in related)
                    if (!parties.TryGetValue(id, out var group) || group.Following != loser.Id || group.Hold != null || !Prepare(group))
                        return Reject("동행 중인 인원의 억류 관계를 확인할 수 없습니다.", out reason);

            RemoveCell(loser.Journey.Cell, loser.Id);
            holds.Remove(hold.Id);
            foreach (var entry in prepared)
            {
                var group = entry.Group;
                group.Journey = entry.Journey; group.Hold = null; group.Following = null;
                group.Captured = group.Definition.Faction != captorFaction;
                group.CaptorFaction = captorFaction; group.CaptureSite = site; group.Resting = false;
            }
            followers.Remove(loser.Id);
            Revision++; reason = null; return true;
        }

        public bool HasFaction(string faction)
        {
            if (faction == null) return false;
            foreach (var definition in definitions.Values) if (definition.Faction == faction) return true;
            return false;
        }

        public bool TryRecoverAtSite(string captiveId, string rescuerId, string site, out string reason)
        {
            if (advancing || notifying || captiveId == rescuerId ||
                !parties.TryGetValue(captiveId ?? "", out var group) || !parties.TryGetValue(rescuerId ?? "", out var rescuer) ||
                group.Hold != null || group.Following != null || group.CaptureSite != site || !group.Journey.Arrived ||
                rescuer.Captured || rescuer.Following != null || rescuer.CaptureSite != null || !rescuer.Journey.Arrived ||
                !HoldsParty(rescuer.Hold, rescuer.Id) || world == null || !world.TryGetSite(site ?? "", out var location) ||
                group.Journey.Cell != location.Cell || rescuer.Journey.Cell != location.Cell)
                return Reject("같은 거점에 억류된 인원과 거점을 단독 점유한 구조 부대가 필요합니다.", out reason);
            group.Captured = group.Definition.Faction != rescuer.Definition.Faction;
            group.Resting = false;
            Attach(group, rescuer, site);
            Revision++; reason = null; return true;
        }
        private TravelPartyView View(TravelParty party)
        {
            var carrier = party.Following == null ? party : parties[party.Following];
            return new TravelPartyView(party, carrier);
        }
        private bool ValidateCapture(TravelHold hold, IReadOnlyList<TravelCapture> captures, out string reason)
        {
            if (captures == null || captures.Count > 1) return Reject("두 부대 조우의 포획 결과가 필요합니다.", out reason);
            foreach (var capture in captures)
                if (string.IsNullOrWhiteSpace(capture.Site) || capture.Winner == capture.Loser ||
                    !parties.TryGetValue(capture.Winner ?? "", out var winner) || !parties.TryGetValue(capture.Loser ?? "", out var loser) ||
                    winner.Hold != hold || loser.Hold != hold || hold.Parties.Count != 2 ||
                    winner.Captured || winner.Following != null || loser.Captured || loser.Following != null)
                    return Reject("확보한 조우 당사자의 포획 결과만 인수할 수 있습니다.", out reason);
            reason = null; return true;
        }
        private void ApplyCapture(TravelCapture capture)
        {
            var loser = parties[capture.Loser]; var winner = parties[capture.Winner];
            RemoveCell(loser.Journey.Cell, loser.Id);
            loser.Captured = true; Attach(loser, winner, capture.Site);
            if (!followers.TryGetValue(loser.Id, out var previous)) return;
            foreach (var id in new List<string>(previous))
            {
                var group = parties[id];
                group.Captured = group.Definition.Faction != winner.Definition.Faction;
                Attach(group, winner, capture.Site);
            }
            followers.Remove(loser.Id);
        }
        private void Attach(TravelParty group, TravelParty carrier, string site)
        {
            if (group.Following != null && followers.TryGetValue(group.Following, out var old)) old.Remove(group.Id);
            group.Following = carrier.Id; group.CaptorFaction = carrier.Definition.Faction; group.CaptureSite = site;
            if (!followers.TryGetValue(carrier.Id, out var related)) followers.Add(carrier.Id, related = new HashSet<string>(StringComparer.Ordinal));
            related.Add(group.Id);
        }
        private void SettleFollowers(TravelParty carrier)
        {
            if (!followers.TryGetValue(carrier.Id, out var related)) return;
            foreach (var id in related)
            {
                var group = parties[id];
                if (!HexJourney.TryCreate(world, carrier.Journey.Cell, carrier.Journey.Cell, out var journey))
                    throw new InvalidOperationException("Cannot settle a captive group at the actual arrival cell.");
                group.Journey = journey; group.Following = null;
            }
            followers.Remove(carrier.Id);
        }
        private int AssistedPeople(TravelParty carrier)
        {
            int count = 0;
            if (followers.TryGetValue(carrier.Id, out var related)) foreach (var id in related) count = checked(count + parties[id].Members.Count);
            return count;
        }
        private static void ValidateCaptivity(Dictionary<string, TravelParty> staged, Dictionary<string, TravelPartyDefinition> definitions)
        {
            foreach (var party in staged.Values)
            {
                bool follows = party.Following != null;
                if (!party.Captured && !follows && party.CaptureSite == null && party.CaptorFaction == null)
                {
                    continue;
                }
                if (party.Hold != null || string.IsNullOrWhiteSpace(party.CaptureSite) || string.IsNullOrWhiteSpace(party.CaptorFaction))
                    throw new ArgumentException("Invalid saved captive group.");
                bool factionKnown = false;
                foreach (var kind in definitions.Values) if (kind.Faction == party.CaptorFaction) { factionKnown = true; break; }
                if (!factionKnown) throw new ArgumentException("Unknown captor faction.");
                if (follows)
                {
                    if (party.Following == party.Id || !staged.TryGetValue(party.Following, out var carrier) || carrier.Captured || carrier.Following != null ||
                        carrier.Definition.Faction != party.CaptorFaction || !party.Captured && party.Definition.Faction != carrier.Definition.Faction)
                        throw new ArgumentException("Missing, cyclic or mismatched captive carrier.");
                }
                else if (!party.Journey.Arrived || !party.Captured && party.Definition.Faction != party.CaptorFaction)
                    throw new ArgumentException("A detained or recovered group must be at its actual destination.");
            }
        }
    }
}
