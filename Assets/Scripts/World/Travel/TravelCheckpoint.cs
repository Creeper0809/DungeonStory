using System;

namespace DungeonStory.World.Travel
{
    [Serializable] public sealed class TravelCheckpoint
    {
        public int version = 1;
        public long nextParty, nextHold;
        public double clock;
        public SavedTravelParty[] parties = Array.Empty<SavedTravelParty>();
        public SavedTravelHold[] holds = Array.Empty<SavedTravelHold>();
    }
    [Serializable] public sealed class SavedTravelParty
    {
        public string id, definition;
        public string[] members;
        public int q, r, targetQ, targetR, originQ, originR;
        public bool captured;
        public bool resting;
        public string following, captorFaction, captureSite;
    }
    [Serializable] public sealed class SavedTravelHold
    {
        public long id;
        public string owner;
        public string[] parties;
    }
}
