using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Runtime
{
    [Serializable] public sealed class JourneyPopulationCheckpoint
    {
        public SavedJourneyBackground[] origins = Array.Empty<SavedJourneyBackground>();
    }
    [Serializable] public sealed class SavedJourneyBackground
    {
        public string party, objective, target;
        public bool localCaptureReturn;
        public string[] training;
    }
    internal sealed class JourneyBackground
    {
        internal readonly BuilderQualifications Training;
        internal readonly string Objective, Target;
        internal readonly bool LocalCaptureReturn;
        internal JourneyBackground(BuilderQualifications training, string objective, string target, bool localCaptureReturn=false)
        { Training = training; Objective = objective; Target = target; LocalCaptureReturn=localCaptureReturn; }
    }
    public sealed partial class JourneyPopulation
    {
        private readonly Dictionary<string, JourneyBackground> origins = new(StringComparer.Ordinal);

        internal bool TryStartCapturedReturn(string carrierDefinition,string captiveDefinition,string carrier,string captive,
            HexCoord from,HexCoord destination,Func<bool> commit,out string reason,bool ownsReturn=true)
        {
            if(!travel.TryStartCapturedReturn(carrierDefinition,captiveDefinition,carrier,captive,from,destination,DungeonStory.World.Spatial.WorldSites.Local,commit,
                out var carrierParty,out var captiveParty,out reason))return false;
            origins.Add(carrierParty,new JourneyBackground(BuilderQualifications.None,null,null,ownsReturn));
            origins.Add(captiveParty,new JourneyBackground(BuilderQualifications.None,null,null));return true;
        }
        public bool OwnsCapturedReturn(string party)=>party!=null && origins.TryGetValue(party,out var origin) && origin.LocalCaptureReturn && travel.TryRead(party,out _);
        public bool TryAdmitCaptive(string partyId, string member, HexCoord home, CellCoord arrival,
            string prison, WorldAdmissions admissions, out string reason)
        {
            if (!travel.TryRead(partyId, out var party) || !party.IsCaptive || party.Following != null ||
                !party.Arrived || party.Cell != home || !origins.TryGetValue(partyId, out var origin))
            { reason = "포로를 데리고 본거지에 도착해야 감옥에 인계할 수 있습니다."; return false; }
            string failure = null;
            bool accepted = travel.TryReceiveCaptive(partyId, member,
                () => admissions.TryReceiveTravelCaptive(member, arrival, prison, origin.Training, origin.Objective, origin.Target, out failure), out reason);
            if (!accepted && failure != null) reason = failure;
            if (accepted && !travel.TryRead(partyId, out _)) origins.Remove(partyId);
            return accepted;
        }

        public JourneyPopulationCheckpoint Capture()
        {
            var rows = new List<SavedJourneyBackground>();
            foreach (var row in origins)
            {
                if (!travel.TryRead(row.Key, out _)) continue;
                var skills = row.Value.Training.Ids; var copy = new string[skills.Count];
                for (int i = 0; i < copy.Length; i++) copy[i] = skills[i];
                rows.Add(new SavedJourneyBackground { party = row.Key, objective = row.Value.Objective, target = row.Value.Target, training = copy, localCaptureReturn=row.Value.LocalCaptureReturn });
            }
            return new JourneyPopulationCheckpoint { origins = rows.ToArray() };
        }
        public void Restore(JourneyPopulationCheckpoint saved, Predicate<string> skillRegistered)
        {
            if (saved?.origins == null) throw new ArgumentException("Missing travelling character backgrounds.");
            var staged = new Dictionary<string, JourneyBackground>(StringComparer.Ordinal);
            foreach (var row in saved.origins)
            {
                if (row?.party == null || row.training == null || !travel.TryRead(row.party, out var group) || group.Definition.PlayerControlled ||
                    !staged.TryAdd(row.party, new JourneyBackground(new BuilderQualifications(row.training),
                        string.IsNullOrEmpty(row.objective) ? null : row.objective, string.IsNullOrEmpty(row.target) ? null : row.target,row.localCaptureReturn)))
                    throw new ArgumentException("Invalid travelling character background.");
                foreach (var skill in row.training) if (!skillRegistered(skill)) throw new ArgumentException("Unknown travelling qualification: " + skill);
                var background = staged[row.party];
                if ((background.Objective == null) != (background.Target == null)) throw new ArgumentException("Incomplete travelling mission background.");
            }
            parties.Clear(); travel.CollectParties(parties);
            foreach(var group in parties)
                if(staged.TryGetValue(group.Id,out var background) && background.LocalCaptureReturn)
                {
                    bool follower=false;
                    foreach(var captive in parties)
                        if(captive.Following==group.Id && captive.IsCaptive && captive.CaptureSite==WorldSites.Local && captive.Origin==group.Origin && captive.Destination==group.Destination && captive.Definition.Faction!=group.Definition.Faction)
                            follower=true;
                    if(group.IsCaptive || group.Following!=null || group.CaptureSite!=null || !follower)
                        throw new ArgumentException("Local captive return has no actual carrier and captive journey: "+group.Id);
                }
            foreach (var group in parties)
                if (!group.Definition.PlayerControlled && !staged.ContainsKey(group.Id)) throw new ArgumentException("Missing travelling background: " + group.Id);
            origins.Clear(); foreach (var row in staged) origins.Add(row.Key, row.Value);
        }
        public void RestoreLegacyBackgrounds()
        {
            origins.Clear(); parties.Clear(); travel.CollectParties(parties);
            foreach (var group in parties) if (!group.Definition.PlayerControlled)
                origins.Add(group.Id, new JourneyBackground(BuilderQualifications.None, null, null));
        }
    }
}
