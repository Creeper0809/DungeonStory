using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public readonly struct RaidTroopRequest
    {
        public RaidRosterEntry Entry { get; }
        public IReadOnlyList<string> Equipment { get; }
        public DungeonStory.World.Construction.BuilderQualifications Training { get; }
        public string Species { get; }
        public IReadOnlyList<RaidProvision> Provisions { get; }
        public RaidTroopRequest(RaidRosterEntry entry, IReadOnlyList<string> equipment, DungeonStory.World.Construction.BuilderQualifications training, string species, IReadOnlyList<RaidProvision> provisions = null)
        { Entry=entry; Equipment=equipment; Training=training; Species=species; Provisions=provisions??Array.Empty<RaidProvision>(); }
    }
    public readonly struct RaidMemberAssignment
    {
        public string Character { get; }
        public string InvaderKind { get; }
        public RaidMemberAssignment(string character,string kind) { Character=character; InvaderKind=kind; }
    }
    public interface IRaidRosterTravel
    {
        bool TryDispatchRoster(long planId, IReadOnlyList<RaidTroopRequest> roster, string objective, string target,
            out string party, out RaidMemberAssignment[] members, out string reason, string sourceId);
        bool ContainsMember(string party, string character);
        bool IsReturningFrom(string source, long plan, string character) => false;
    }
    public interface IRaidTravel
    {
        bool TryDispatch(long planId, int count, IReadOnlyList<string> equipment, DungeonStory.World.Construction.BuilderQualifications training,
            string objective, string target, out string party, out string reason, string sourceId = null, string species = null);
        bool TryPeekArrival(string party, out string character);
        bool TryReceive(string party, string character, Func<CellCoord> location, out string reason);
        bool IsApproaching(string party);
        bool TryEndApproach(string party, out int removed);
        void Validate(string party, int remaining, string sourceId = null);
        bool TryEstimateArrival(string party, out double seconds, string sourceId = null);
        bool OwnsMusterParty(string party);
    }
}
