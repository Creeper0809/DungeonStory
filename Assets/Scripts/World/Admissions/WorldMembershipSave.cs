using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Persistence
{
    [Serializable] public abstract class WorldMembershipSave
    {
        public int version;
        public SavedVisitingBody[] visitingBodies, awayBodies, fortBodies;
        public SavedKin[] kin;
        public PatronageSave patrons;
        public CaptivityCheckpoint captivity;
        public bool receptionOpen;
        public SavedCell entrance;
        public int guestBudget;
        public double nextGuestSeconds;
    }
    [Serializable] public sealed class SavedVisitingBody
    {
        public string id;
        public SavedBody body;
    }
}
