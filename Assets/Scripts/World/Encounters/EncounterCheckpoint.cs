using System;

namespace DungeonStory.World.Encounters
{
    [Serializable] public sealed class EncounterCheckpoint
    {
        public int version = 2;
        public long sequence;
        public SavedEncounter[] sessions = Array.Empty<SavedEncounter>();
        public SavedEncounterPair[] blocked = Array.Empty<SavedEncounterPair>();
    }
    [Serializable] public sealed class SavedEncounter
    {
        public string id, decider, other, rule, option, operation, summary, problem;
        public int phase, q, r;
        public SavedEncounterRedirect[] redirects;
        public SavedEncounterCapture[] captures;
    }
    [Serializable] public sealed class SavedEncounterCapture
    {
        public string winner, loser, site;
    }
    [Serializable] public sealed class SavedEncounterRedirect
    {
        public string party;
        public int q, r;
    }
    [Serializable] public sealed class SavedEncounterPair
    {
        public string first, second;
        public int firstQ, firstR, secondQ, secondR;
    }
}
